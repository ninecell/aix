using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Reload;

// 为单个业务单例服务准备并应用新版本。
// 说明：服务在处理重载请求时自行迁移状态、替换实例并清理旧版本。
internal sealed class Reloader
{
    // 等待服务准备好切换版本的最长时间。
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    // 准备重载时生效的服务定义。
    private readonly ServiceDefinition _baseline;
    // 待切换到的新服务定义。
    private readonly ServiceDefinition _candidate;

    // 保存准备更新时的服务定义和候选定义，供提交时核对。
    private Reloader(ServiceDefinition baseline, ServiceDefinition candidate)
    {
        _baseline = baseline;
        _candidate = candidate;
    }

    // 根据变更的程序集文件准备新的服务定义。
    // 说明：只需提供改动过的文件，其他依赖沿用该服务当前版本的文件。
    // 注意：不能增删服务依赖，也不能把单例改成多实例服务。
    internal static Reloader Prepare(string kind, IEnumerable<string> files)
    {
        var baseline = ServiceRegistry.GetDefinition(kind)
                       ?? throw new InvalidOperationException($"Unknown service: {kind}");
        CheckSingleton(baseline.Descriptor);
        var entry = baseline.Descriptor.AssemblyName;
        // TODO: 从 Assemblies.Current 准备完整候选集合，沿上行依赖找出所有受影响的服务实例。
        // 全部准备成功后，统一切换这些实例、程序集集合和节点装载计划。命令声明变化需要重启。
        // 下面的集合只包含目标服务所需的程序集，不能作为进程版本发布。
        var (assemblies, plan) = baseline.Plan.Update(entry, files);
        using var types = assemblies.ScanTypes([assemblies.Find(entry).Dll]);
        if (!ServiceDiscovery.Discover(types).TryGetValue(kind, out var descriptor))
            throw new InvalidOperationException($"Service missing from reload candidate: {kind}");
        CheckSingleton(descriptor);

        // 单独重载服务不会重新计算节点的启动顺序，因此不能改变服务依赖。
        var dependencies = descriptor.Depends.ToHashSet(StringComparer.Ordinal);
        if (dependencies.Count != descriptor.Depends.Length || !dependencies.SetEquals(baseline.Descriptor.Depends))
            throw new NotSupportedException($"Cannot change service dependencies during singleton reload: {kind}");
        return new Reloader(baseline, new ServiceDefinition(descriptor, plan));
    }

    // 检查服务是否为允许单独重载的业务单例。
    private static void CheckSingleton(ServiceDescriptor descriptor)
    {
        if (!descriptor.IsSingleton() || string.Equals(descriptor.AssemblyName,
                typeof(Reloader).Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Expected a business singleton: {descriptor.Kind}");
    }

    // 请求服务切换到新版本，并等待切换结果。
    // 注意：准备期间如果服务已切换过版本，本次请求会被拒绝。
    internal async Task Apply()
    {
        var kind = _candidate.Descriptor.Kind;
        var target = ServiceRegistry.Get(new ServiceIdentity(kind, "main"));
        var tx = new Transaction();
        var request = new ReloadRequest(_baseline, _candidate, tx);
        var completion = target.Request(request, Timeout + Timeout);
        try
        {
            // 目标服务可能已退出，请求一旦失败就不必再等待就绪通知。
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
            // 服务可能尚未处理请求，回滚后仍要等待请求结束或超时。
            await completion;
            throw;
        }
        catch
        {
            tx.Rollback();
            throw;
        }

        // 提交后不能回滚，即使等待确认超时或旧版本清理失败也不例外。
        tx.Commit();
        if (await completion is not { Ok: true })
            throw new InvalidOperationException($"Reload not confirmed: {kind}");
    }
}
