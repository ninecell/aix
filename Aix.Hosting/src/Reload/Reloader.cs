using Aix.Alc;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Reload;

// 只协调一个业务单例。发布定义、替换实例和退役旧环境由该实例的邮箱负责。
internal static class Reloader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    internal static async Task Reload(ServiceDescriptor descriptor, AssemblyPlan assemblies)
    {
        var current = ServiceRegistry.GetDescriptor(descriptor.Kind)
                      ?? throw new InvalidOperationException($"Unknown service: {descriptor.Kind}");
        var hosting = typeof(Reloader).Assembly.GetName().Name;
        if (!current.IsSingleton() || !descriptor.IsSingleton() ||
            current.AssemblyName == hosting || descriptor.AssemblyName == hosting)
            throw new NotSupportedException($"Expected a business singleton: {descriptor.Kind}");

        var target = ServiceRegistry.Get(new ServiceIdentity(descriptor.Kind, "main"));
        var tx = new Transaction();
        var request = new ReloadRequest(new ServiceDefinition(descriptor, assemblies), tx);
        var completion = target.Request(request, Timeout + Timeout);
        try
        {
            // 请求可能在准备之前就失败（如目标已退出），不必空等就绪超时。
            var ready = await Task.WhenAny(tx.ReadyTask, completion).WaitAsync(Timeout);
            if (ready != tx.ReadyTask || !await tx.ReadyTask)
            {
                await completion;
                throw new InvalidOperationException($"Reload not ready: {descriptor.Kind}");
            }
        }
        catch (TimeoutException)
        {
            tx.Rollback();
            // 即使邮箱稍后才取到请求，也要等它结束或报出请求超时。
            await completion;
            throw;
        }
        catch
        {
            tx.Rollback();
            throw;
        }

        // 提交决定不可撤销。提交后超时或旧代清理失败，不能声称已经回滚。
        tx.Commit();
        if (await completion is not { Ok: true })
            throw new InvalidOperationException($"Reload not confirmed: {descriptor.Kind}");
    }
}
