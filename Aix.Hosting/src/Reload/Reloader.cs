using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Reload;

// 只协调一个业务单例。发布定义、替换实例和退役旧环境由该实例的邮箱负责。
internal sealed class Reloader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly ServiceDefinition _baseline;
    private readonly ServiceDefinition _candidate;

    private Reloader(ServiceDefinition baseline, ServiceDefinition candidate)
    {
        _baseline = baseline;
        _candidate = candidate;
    }

    // 只传这次改动的文件。未改动的依赖沿用该服务上次提交的版本，不回到节点启动时的版本。
    internal static Reloader Prepare(string kind, IEnumerable<string> files)
    {
        var baseline = ServiceRegistry.GetDefinition(kind)
                       ?? throw new InvalidOperationException($"Unknown service: {kind}");
        CheckSingleton(baseline.Descriptor);
        var entry = baseline.Descriptor.AssemblyName;
        var (assemblies, plan) = baseline.Plan.Update(entry, files);
        using var types = assemblies.ScanTypes([assemblies.Find(entry).Dll]);
        if (!ServiceDiscovery.Discover(types).TryGetValue(kind, out var descriptor))
            throw new InvalidOperationException($"Service missing from reload candidate: {kind}");
        CheckSingleton(descriptor);

        // 单例换代不重新编排节点，增删服务依赖必须由节点整体处理。
        var dependencies = descriptor.Depends.ToHashSet(StringComparer.Ordinal);
        if (dependencies.Count != descriptor.Depends.Length || !dependencies.SetEquals(baseline.Descriptor.Depends))
            throw new NotSupportedException($"Cannot change service dependencies during singleton reload: {kind}");
        return new Reloader(baseline, new ServiceDefinition(descriptor, plan));
    }

    private static void CheckSingleton(ServiceDescriptor descriptor)
    {
        if (!descriptor.IsSingleton() || string.Equals(descriptor.AssemblyName,
                typeof(Reloader).Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Expected a business singleton: {descriptor.Kind}");
    }

    // 服务在自己的邮箱中完成迁移和提交。准备期间若已换过版本，旧请求会被拒绝。
    internal async Task Apply()
    {
        var kind = _candidate.Descriptor.Kind;
        var target = ServiceRegistry.Get(new ServiceIdentity(kind, "main"));
        var tx = new Transaction();
        var request = new ReloadRequest(_baseline, _candidate, tx);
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
