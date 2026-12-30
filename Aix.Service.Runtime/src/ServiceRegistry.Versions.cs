using System.Runtime.CompilerServices;
using Aix.Alc;

namespace Aix.Service.Runtime;

// 记录服务实例编号、版本序号和本次更新要替换的加载上下文编号。
// 说明：初次创建时 ReplacesId 为 null，更新提交后仍保留被替换的上下文编号。
internal sealed record ServiceVersion(long InstanceId, long Generation, long? ReplacesId = null)
{
    // 表示此版本是否为尚未提交的候选版本，取消后仍为 true。
    internal bool IsCandidate { get; init; } = ReplacesId.HasValue;
}

internal static partial class ServiceRegistry
{
    // 按加载上下文记录服务版本，供查询当前状态和卸载历史。
    // 注意：诊断快照可能在运行时卸载后仍被保留，不能通过它引用运行时程序集中的类型。
    private static readonly ConditionalWeakTable<ContextIdentity, Tuple<long, long, long?, bool>> Versions = new();

    // 将实例编号、版本序号、替换目标和候选标记关联到指定加载上下文。
    private static void SaveVersion(ContextIdentity identity, ServiceVersion version) =>
        Versions.AddOrUpdate(identity, Tuple.Create(version.InstanceId, version.Generation, version.ReplacesId, version.IsCandidate));

    // 为指定服务版本创建独立的程序集加载上下文。
    // 注意：候选版本可加载自己的程序集，但提交前不允许其他上下文共享这些程序集。
    internal static AssemblyContext CreateContext(AssemblyPlan plan, string name, ServiceVersion version)
    {
        var identity = ContextRegistry.NewIdentity(name);
        SaveVersion(identity, version);
        // 创建失败时释放对其他上下文的访问凭证可能触发卸载回调，因此创建时不能持有服务登记锁。
        return ContextRegistry.Create(plan, identity, allowSharing: !version.IsCandidate);
    }

    // 查询加载上下文关联的服务版本，未记录版本时返回 null。
    // 说明：即使传入旧快照，返回的也是查询时的候选标记。
    internal static ServiceVersion? VersionOf(ContextInfo context)
    {
        if (!Versions.TryGetValue(context.Identity, out var data)) return null;
        var (instanceId, generation, replacesId, isCandidate) = data;
        return new ServiceVersion(instanceId, generation, replacesId) { IsCandidate = isCandidate };
    }

    // 按编号查询加载上下文及关联的服务版本，找不到上下文时返回 null。
    internal static (ContextInfo Context, ServiceVersion? Version)? GetContext(long id)
    {
        lock (Gate)
        {
            if (ContextRegistry.GetInfo(id) is not { } context) return null;
            return (context, VersionOf(context));
        }
    }

    // 列出加载上下文及关联的服务版本，查询期间不会切换服务版本。
    // 说明：按程序集简单名筛选时，只返回加载或共享过该程序集且尚未确认回收的上下文。
    internal static IReadOnlyList<(ContextInfo Context, ServiceVersion? Version)> ListContexts(string? assembly = null)
    {
        lock (Gate)
        {
            var contexts = assembly is null ? ContextRegistry.List() : ContextRegistry.FindByAssembly(assembly);
            return contexts.Select(c => (c, VersionOf(c))).ToArray();
        }
    }

    // 让候选版本接替同一实例的指定旧版本，允许其他上下文共享新版程序集。
    // 说明：旧上下文不再接受新访问，已有访问仍然有效。
    // 注意：须按上下文编号递增加锁以避免死锁，释放旧上下文时不能持有提交锁。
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
