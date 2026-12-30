using System.Runtime.CompilerServices;
using Aix.Alc;

namespace Aix.Service.Runtime;

// 标识服务实例的某一代及其准备接替的装载环境。只保存编号，不引用业务对象。
internal sealed record ServiceVersion(long InstanceId, long Generation, long? ReplacesId = null)
{
    // 提交后仍保留替换目标，供诊断查询。
    internal bool IsCandidate { get; init; } = ReplacesId.HasValue;
}

internal static partial class ServiceRegistry
{
    // 按环境身份保存诊断所需的版本数据，最后一份环境记录消失后自动清理。
    // 注意：历史记录可能比运行时活得久。弱表的值只能用默认环境的类型，否则会阻止运行时卸载。
    private static readonly ConditionalWeakTable<ContextIdentity, Tuple<long, long, long?, bool>> Versions = new();

    // 保存版本的纯数据，不让诊断历史保留 ServiceVersion 的类型。
    private static void SaveVersion(ContextIdentity identity, ServiceVersion version) =>
        Versions.AddOrUpdate(identity, Tuple.Create(version.InstanceId, version.Generation, version.ReplacesId, version.IsCandidate));

    // 为服务创建独立环境。候选可以加载自己的程序集，但提交前不得对外提供。
    internal static AssemblyContext CreateContext(AssemblyPlan plan, string name, ServiceVersion version)
    {
        var identity = ContextRegistry.NewIdentity(name);
        SaveVersion(identity, version);
        // 创建失败时归还已取得的借用可能触发卸载回调，不能持有服务登记锁。
        return ContextRegistry.Create(plan, identity, allowSharing: !version.IsCandidate);
    }

    // 查询当前或已退役环境所属的服务版本。非服务环境不关联版本。
    internal static ServiceVersion? VersionOf(ContextInfo context)
    {
        if (!Versions.TryGetValue(context.Identity, out var data)) return null;
        var (instanceId, generation, replacesId, isCandidate) = data;
        return new ServiceVersion(instanceId, generation, replacesId) { IsCandidate = isCandidate };
    }

    // 按编号取得环境状态和同一时刻的服务版本。
    internal static (ContextInfo Context, ServiceVersion? Version)? GetContext(long id)
    {
        lock (Gate)
        {
            if (ContextRegistry.GetInfo(id) is not { } context) return null;
            return (context, VersionOf(context));
        }
    }

    // 取得不会跨越一次服务提交的诊断快照，可按程序集简单名筛选。
    internal static IReadOnlyList<(ContextInfo Context, ServiceVersion? Version)> ListContexts(string? assembly = null)
    {
        lock (Gate)
        {
            var contexts = assembly is null ? ContextRegistry.List() : ContextRegistry.FindByAssembly(assembly);
            return contexts.Select(c => (c, VersionOf(c))).ToArray();
        }
    }

    // 确认候选只接替自己的原版本，停止旧环境的新访问并开放新环境的共享。
    // 说明：候选总在原环境之后创建，按编号顺序保护两者，实际卸载留到提交锁外。
    internal static void Replace(AssemblyContext previous, AssemblyContext candidate)
    {
        lock (Gate)
        {
            var old = VersionOf(previous.Info);
            var next = VersionOf(candidate.Info);
            if (old is not { IsCandidate: false } || next is not { IsCandidate: true } ||
                next.ReplacesId != previous.Id || next.InstanceId != old.InstanceId ||
                next.Generation <= old.Generation || candidate.Id <= previous.Id)
                throw new InvalidOperationException($"Invalid service replacement: {previous.Id} -> {candidate.Id}");

            using var first = previous.LockState();
            using var second = candidate.LockState();
            if (candidate.Info.State != ContextState.Active)
                throw new InvalidOperationException($"Context not active: {candidate.Id}");
            previous.StopAccepting();
            SaveVersion(candidate.Info.Identity, next with { IsCandidate = false });
            candidate.AllowSharing();
        }
    }
}
