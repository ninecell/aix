using System.Reflection;
using Aix.Alc;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Reload;

// 只协调一个业务单例。发布定义、替换实例和退役旧环境由该实例的邮箱负责。
internal sealed class Reloader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly ServiceDefinition _baseline;

    // 准备候选表之前就要记住原定义，不能等到投递请求时再找最新版。
    internal Reloader(string kind)
    {
        _baseline = ServiceRegistry.GetDefinition(kind)
                    ?? throw new InvalidOperationException($"Unknown service: {kind}");
        CheckSingleton(_baseline.Descriptor);
    }

    internal Task Reload(AssemblyRegistry candidate, IEnumerable<string> files, params Assembly[] shared)
    {
        var kind = _baseline.Descriptor.Kind;
        // 先核对共享契约与依赖来源，再按同一份内容发现服务。
        var entries = files.Select(Path.GetFullPath).ToArray();
        var plan = AssemblyPlan.FromSnapshot(candidate, entries, shared);
        using var types = TypeScanner.ScanSnapshot(candidate, entries);
        if (!ServiceDiscovery.Discover(types).TryGetValue(kind, out var descriptor))
            throw new InvalidOperationException($"Service missing from reload candidate: {kind}");
        CheckSingleton(descriptor);
        // 单例换代不重新编排节点，增删服务依赖必须由节点整体处理。
        var dependencies = descriptor.Depends.ToHashSet(StringComparer.Ordinal);
        if (dependencies.Count != descriptor.Depends.Length || !dependencies.SetEquals(_baseline.Descriptor.Depends))
            throw new NotSupportedException($"Cannot change service dependencies during singleton reload: {kind}");
        return Apply(new ServiceDefinition(descriptor, plan.ForEntry(descriptor.AssemblyName)));
    }

    private static void CheckSingleton(ServiceDescriptor descriptor)
    {
        if (!descriptor.IsSingleton() || string.Equals(descriptor.AssemblyName,
                typeof(Reloader).Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Expected a business singleton: {descriptor.Kind}");
    }

    private async Task Apply(ServiceDefinition definition)
    {
        var kind = definition.Descriptor.Kind;
        var target = ServiceRegistry.Get(new ServiceIdentity(kind, "main"));
        var tx = new Transaction();
        var request = new ReloadRequest(_baseline, definition, tx);
        var completion = target.Request(request, Timeout + Timeout);
        try
        {
            // 请求可能在准备之前就失败（如目标已退出），不必空等就绪超时。
            var ready = await Task.WhenAny(tx.ReadyTask, completion).WaitAsync(Timeout);
            if (ready != tx.ReadyTask || !await tx.ReadyTask)
            {
                await completion;
                throw new InvalidOperationException($"Reload not ready: {kind}");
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
            throw new InvalidOperationException($"Reload not confirmed: {kind}");
    }
}
