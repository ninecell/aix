using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 按编号管理进程中的装载环境，提供环境创建、状态查询和卸载重试。
internal static class ContextRegistry
{
    // 默认装载环境的固定编号。
    internal const long DefaultId = 1;

    // 卸载历史的保留条数。超过这个数量时，只清理已确认回收的记录。
    private const int HistoryLimit = 128;

    // 最近分配的环境编号。
    private static long _lastId = DefaultId;

    // 保护环境登记、角色变更和版本切换的锁。
    internal static readonly Lock Gate = new();

    // 仍在管理的装载环境，包括尚未完成卸载的环境。
    private static readonly Dictionary<long, AssemblyContext> Registered = [];

    // 已发起卸载的环境记录，用于查询最后状态和确认回收。
    private static readonly Dictionary<long, Retired> History = [];

    // 为指定所有者创建共享环境，供其他环境复用其中的程序集。
    public static AssemblyContext CreateShared(string owner, AssemblyPlan plan, long generation = 1)
    {
        lock (Gate)
        {
            CheckSharedOwner(owner);
            return Create(ContextKind.Shared, owner, plan, 0, generation);
        }
    }

    // 检查该所有者是否已有生效或待切换的共享环境。
    private static void CheckSharedOwner(string owner)
    {
        if (Registered.Values.Any(c => c.Kind == ContextKind.Shared && c.Info.Owner == owner &&
                                       c.Info.State is ContextState.Active or ContextState.Candidate))
            throw new InvalidOperationException($"Shared context already registered: {owner}");
    }

    // 允许其他环境借用指定程序集所在的临时环境。
    // 说明：不重新加载程序集，也不改变由谁负责释放环境。
    internal static void MakeShared(Assembly assembly)
    {
        var source = AssemblyLoadContext.GetLoadContext(assembly);
        if (source == AssemblyLoadContext.Default) return;
        if (source is not AssemblyContext.Loader loader)
            throw new InvalidOperationException($"Unregistered assembly context: {assembly.FullName}");

        lock (Gate)
        {
            var context = loader.Owner;
            if (Registered.GetValueOrDefault(context.Id) != context || context.Info.State != ContextState.Active)
                throw new InvalidOperationException($"Context not active: {context.Id}");
            if (context.Kind == ContextKind.Shared) return;
            if (context.Kind != ContextKind.Temporary)
                throw new InvalidOperationException($"Cannot share a {context.Kind} context: {context.Id}");

            CheckSharedOwner(context.Info.Owner);
            context.MakeShared();
        }
    }

    // 为指定的共享环境创建候选版本，现有装载计划仍使用原版本。
    public static AssemblyContext CreateSharedCandidate(long activeId, AssemblyPlan plan, long generation)
    {
        lock (Gate)
        {
            var active = Shared(activeId, ContextState.Active);
            if (generation <= active.Info.Generation) throw new ArgumentOutOfRangeException(nameof(generation));
            if (Registered.Values.Any(c => c.Info.ReplacesId == activeId && c.Info.State == ContextState.Candidate))
                throw new InvalidOperationException($"Shared candidate already registered for context: {activeId}");
            return Create(ContextKind.Shared, active.Info.Owner, plan, 0, generation, activeId);
        }
    }

    // 启用候选共享环境，并让旧环境停止接受新借用。
    // 注意：旧环境卸载失败不会撤销已经生效的切换。
    public static void PromoteShared(long candidateId)
    {
        AssemblyContext previous;
        lock (Gate)
        {
            var candidate = Shared(candidateId, ContextState.Candidate);
            previous = Shared(candidate.Info.ReplacesId.GetValueOrDefault(), ContextState.Active);
            previous.BeginRetirement();
            candidate.Promote();
        }

        previous.Release();
    }

    // 取消候选共享环境，保留原来生效的版本。
    public static void CancelShared(long candidateId)
    {
        AssemblyContext candidate;
        lock (Gate)
        {
            candidate = Shared(candidateId, ContextState.Candidate);
            candidate.BeginRetirement();
        }

        candidate.Release();
    }

    // 按编号查找共享环境，并确认其状态符合要求。
    private static AssemblyContext Shared(long id, ContextState state)
    {
        if (Registered.TryGetValue(id, out var context) && context.Kind == ContextKind.Shared &&
            context.Info.State == state)
            return context;
        throw new InvalidOperationException($"Expected a shared context in state {state}: {id}");
    }

    // 为一次独立操作创建临时装载环境。
    public static AssemblyContext CreateTemporary(string owner, AssemblyPlan plan)
    {
        return Create(ContextKind.Temporary, owner, plan, 0, 0);
    }

    // 为指定服务实例创建一个独立的装载环境。
    public static AssemblyContext CreateService(string owner, long instanceId, long generation, AssemblyPlan plan)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(instanceId);
        return Create(ContextKind.Service, owner, plan, instanceId, generation);
    }

    // 为同一个服务实例创建下一代的候选环境。
    internal static AssemblyContext CreateServiceCandidate(AssemblyContext previous, long generation, AssemblyPlan plan)
    {
        var active = previous.Info;
        if (active.Kind != ContextKind.Service || active.State != ContextState.Active ||
            generation <= active.Generation)
            throw new InvalidOperationException($"Invalid service generation: {active.Id} -> {generation}");
        return Create(ContextKind.Service, active.Owner, plan, active.InstanceId, generation, active.Id);
    }

    // 创建并登记装载环境，为它分配唯一编号。
    private static AssemblyContext Create(ContextKind kind, string owner, AssemblyPlan plan, long instanceId,
        long generation, long? replacesId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(plan);
        if (kind != ContextKind.Temporary) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        var id = Interlocked.Increment(ref _lastId);
        var state = replacesId.HasValue ? ContextState.Candidate : ContextState.Active;
        var info = new ContextInfo(id, kind, owner, instanceId, generation, state, true, 0, [])
            { ReplacesId = replacesId };
        var context = new AssemblyContext(info, plan);
        lock (Gate)
        {
            Registered.Add(id, context);
        }

        return context;
    }

    // 按环境编号重试失败的卸载。
    // 注意：.NET 不会重新执行上次被异常中断的卸载回调。
    public static void RetryUnload(long id)
    {
        AssemblyContext context;
        lock (Gate)
        {
            context = Registered.GetValueOrDefault(id) ?? throw new InvalidOperationException($"Unknown context: {id}");
        }

        if (context.BeginRetirement(true)) context.Release();
    }

    // 按编号借用装载环境，返回访问凭证。
    // 注意：用完程序集及其反射对象后再释放凭证。
    public static ContextAccess Acquire(long id)
    {
        AssemblyContext? context;
        lock (Gate)
        {
            context = Registered.GetValueOrDefault(id);
        }

        return context?.Acquire() ?? throw new InvalidOperationException($"Context not active: {id}");
    }

    // 按编号列出默认环境、已登记的环境和保留的卸载记录。
    public static IReadOnlyList<ContextInfo> List()
    {
        List<ContextInfo> result;
        lock (Gate)
        {
            TrimHistory();
            result = [.. History.Values.Select(r => r.Info)];
            // 角色转换和版本切换也使用这把锁，避免一次查询同时看到切换前后的状态。
            result.AddRange(Registered.Values.Select(c => c.Snapshot()));
        }

        result.Add(DefaultInfo());
        return result.OrderBy(c => c.Id).ToArray();
    }

    // 按编号查询环境状态，找不到记录时返回 null。
    public static ContextInfo? GetInfo(long id)
    {
        if (id == DefaultId) return DefaultInfo();
        AssemblyContext? context;
        lock (Gate)
        {
            if (History.TryGetValue(id, out var retired)) return retired.Info;
            context = Registered.GetValueOrDefault(id);
        }

        return context?.Snapshot();
    }

    // 按程序集简单名查找已加载或借用过它、尚未确认回收的环境。
    public static IReadOnlyList<ContextInfo> FindByAssembly(string name)
    {
        return List()
            .Where(c => c.State != ContextState.Unloaded &&
                        c.Assemblies.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    // 提取程序集的名称、版本、模块标识和来源环境编号。
    internal static AssemblyInfo Describe(Assembly assembly, AssemblyLoadContext? source)
    {
        var name = assembly.GetName();
        return new AssemblyInfo(name.Name!, name.Version?.ToString() ?? "", assembly.ManifestModule.ModuleVersionId,
            source is AssemblyContext.Loader loader ? loader.Owner.Id : DefaultId);
    }

    // 获取默认环境的状态和已加载程序集列表。
    private static ContextInfo DefaultInfo()
    {
        var context = AssemblyLoadContext.Default;
        return new ContextInfo(DefaultId, ContextKind.Default, "process", 0, 0, ContextState.Active, false, 0,
            context.Assemblies.Select(a => Describe(a, context)).ToArray());
    }

    // 移除环境的登记，保存最后的状态和用于判断回收的弱引用。
    internal static void Detach(AssemblyContext context)
    {
        var loader = context.LoadContext;
        // 借来的程序集可能仍被其他环境使用，不能用它们判断当前环境是否已回收。
        var retired = new Retired(context.Snapshot(), new WeakReference(loader, true),
            loader.Assemblies.Select(a => new WeakReference(a, true)).ToArray());
        lock (Gate)
        {
            Registered.Remove(context.Id);
            History[context.Id] = retired;
            TrimHistory();
        }
    }

    // 清理较早且已确认回收的环境记录，保留尚未回收的记录。
    private static void TrimHistory()
    {
        if (History.Count <= HistoryLimit) return;
        var expired = History.Where(p => p.Value.Collected).Select(p => p.Key)
            .Order().Take(History.Count - HistoryLimit).ToArray();
        foreach (var id in expired) History.Remove(id);
    }

    // 保存环境卸载时的状态，并跟踪加载器和私有程序集是否已回收。
    private sealed record Retired(ContextInfo Last, WeakReference Loader, WeakReference[] Owned)
    {
        // 加载器和该环境自己的程序集是否都已回收。
        internal bool Collected => !Loader.IsAlive && !Owned.Any(a => a.IsAlive);

        // 返回环境最后的状态，确认回收后标为 Unloaded。
        internal ContextInfo Info => Collected ? Last with { State = ContextState.Unloaded } : Last;
    }
}

// 装载环境的访问凭证。使用期间，环境会推迟卸载。
internal sealed class ContextAccess : IDisposable
{
    // 凭证对应的装载环境，归还凭证后为 null。
    private AssemblyContext? _context;

    // 为已登记的一次访问创建凭证。
    internal ContextAccess(AssemblyContext context)
    {
        _context = context;
    }

    // 结束这次借用，重复释放不会再次扣减访问次数。
    public void Dispose()
    {
        Interlocked.Exchange(ref _context, null)?.Release();
    }

    // 按简单名查找借用环境已经加载的程序集，找不到时返回 null。
    public Assembly? Get(string name)
    {
        var context = _context ?? throw new ObjectDisposedException(nameof(ContextAccess));
        return context.LoadContext.Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
