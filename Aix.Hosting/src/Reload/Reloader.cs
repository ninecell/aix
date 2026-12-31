using Aix.Hosting.Booting;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Reload;

// 为单个业务单例服务准备并应用新版本。
// 说明：重载时迁移服务对象的状态，已有服务引用仍然有效。
// 注意：只更新目标服务的定义和运行环境，不更新其他服务、进程程序集集合或节点装载计划。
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

    // 根据原定义与同一目标版本生成的候选定义准备单例交接，不再选择文件或创建计划。
    internal static Reloader Prepare(ServiceDefinition baseline, ServiceDefinition candidate)
    {
        CheckSingleton(baseline.Descriptor);
        var descriptor = candidate.Descriptor with { Depends = [.. candidate.Descriptor.Depends] };
        if (descriptor.Kind != baseline.Descriptor.Kind ||
            !string.Equals(descriptor.AssemblyName, baseline.Descriptor.AssemblyName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Service mismatch: {baseline.Descriptor.Kind}");
        CheckSingleton(descriptor);

        // 单独重载服务不会重新计算节点的启动顺序，因此不能改变服务依赖。
        var dependencies = descriptor.Depends.ToHashSet(StringComparer.Ordinal);
        if (dependencies.Count != descriptor.Depends.Length || !dependencies.SetEquals(baseline.Descriptor.Depends))
            throw new NotSupportedException($"Cannot change service dependencies during singleton reload: {descriptor.Kind}");
        return new Reloader(baseline, new ServiceDefinition(descriptor, candidate.Plan));
    }

    // 检查服务是否为允许单独重载的业务单例。
    private static void CheckSingleton(ServiceDescriptor descriptor)
    {
        if (!descriptor.IsSingleton() || string.Equals(descriptor.AssemblyName,
                typeof(Reloader).Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Expected a business singleton: {descriptor.Kind}");
    }

    // 请求服务切换到新版本，并等待切换结果。
    // 注意：准备后若服务定义已被替换，本次请求会被拒绝。
    // 注意：发出提交决定后不能再取消更新，等待响应超时也不代表仍在使用旧版本。
    internal async Task Apply()
    {
        var kind = _candidate.Descriptor.Kind;
        var node = NodeAssemblies.Current;
        if (node.Get(_candidate.Descriptor.AssemblyName) != _candidate.Plan)
            throw new InvalidOperationException($"Service plan is not current: {kind}");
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
            // 等待期间可能已停服或有其他目标版本发布，不能再批准旧请求。
            if (NodeAssemblies.Current != node)
                throw new InvalidOperationException($"Service plan is not current: {kind}");
            tx.Commit();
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

        // 允许提交后，服务还要核对当前定义，只有收到成功响应才能确认切换成功。
        if (await completion is not { Ok: true })
            throw new InvalidOperationException($"Reload not confirmed: {kind}");
    }
}
