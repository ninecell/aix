using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 一个进程一份。按环境编号登记，不能以程序集名或逻辑服务名代替实例和代次。
public static class ContextRegistry
{
    internal const long DefaultId = 1;
    private static long _lastId = DefaultId;
    internal static readonly Lock Gate = new();
    private static readonly Dictionary<long, AssemblyContext> Registered = [];
    private static readonly Dictionary<long, Retired> History = [];
    private const int HistoryLimit = 128;

    public static AssemblyContext CreateShared(string owner, string rootFile)
        => CreateShared(owner, AssemblyPlan.FromRoot(rootFile));

    public static AssemblyContext CreateShared(string owner, AssemblyPlan plan, long generation = 1)
    {
        lock (Gate)
        {
            CheckSharedOwner(owner);
            return Create(ContextKind.Shared, owner, plan, 0, generation);
        }
    }

    private static void CheckSharedOwner(string owner)
    {
        if (Registered.Values.Any(c => c.Kind == ContextKind.Shared && c.Info.Owner == owner &&
                c.Info.State is ContextState.Active or ContextState.Candidate))
            throw new InvalidOperationException($"Shared context already registered: {owner}");
    }

    // 按实际程序集定位，不按名字猜。只改变整个环境的角色，借用哪些程序集仍由 AssemblyPlan 指定。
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

    // 明确指向要替换的那一代，不通过名字查找依赖，也不改变已有计划的来源。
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

    // 只切换登记关系。旧环境卸载失败时，新环境已经生效，不按清理结果回滚。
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

    private static AssemblyContext Shared(long id, ContextState state)
    {
        if (Registered.TryGetValue(id, out var context) && context.Kind == ContextKind.Shared && context.Info.State == state)
            return context;
        throw new InvalidOperationException($"Expected a shared context in state {state}: {id}");
    }

    public static AssemblyContext CreateTemporary(string owner, string rootFile)
        => CreateTemporary(owner, AssemblyPlan.FromRoot(rootFile));

    public static AssemblyContext CreateTemporary(string owner, AssemblyPlan plan)
        => Create(ContextKind.Temporary, owner, plan, 0, 0);

    public static AssemblyContext CreateService(string owner, long instanceId, long generation, AssemblyPlan plan)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(instanceId);
        return Create(ContextKind.Service, owner, plan, instanceId, generation);
    }

    internal static AssemblyContext CreateServiceCandidate(AssemblyContext previous, long generation, AssemblyPlan plan)
    {
        var active = previous.Info;
        if (active.Kind != ContextKind.Service || active.State != ContextState.Active || generation <= active.Generation)
            throw new InvalidOperationException($"Invalid service generation: {active.Id} -> {generation}");
        return Create(ContextKind.Service, active.Owner, plan, active.InstanceId, generation, active.Id);
    }

    private static AssemblyContext Create(ContextKind kind, string owner, AssemblyPlan plan, long instanceId,
        long generation, long? replacesId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(plan);
        if (kind != ContextKind.Temporary) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        var id = Interlocked.Increment(ref _lastId);
        var state = replacesId.HasValue ? ContextState.Candidate : ContextState.Active;
        var info = new ContextInfo(id, kind, owner, instanceId, generation, state, true, 0, []) { ReplacesId = replacesId };
        var context = new AssemblyContext(info, plan);
        lock (Gate) Registered.Add(id, context);
        return context;
    }

    // 最后一个访问者可能只拿着凭证，失败后可凭环境编号继续清理。
    public static void RetryUnload(long id)
    {
        AssemblyContext context;
        lock (Gate) context = Registered.GetValueOrDefault(id) ?? throw new InvalidOperationException($"Unknown context: {id}");
        if (context.BeginRetirement(retry: true)) context.Release();
    }

    // 临时反射访问要覆盖实际使用期，不能在凭证释放后继续保存取得的反射对象。
    public static ContextAccess Acquire(long id)
    {
        AssemblyContext? context;
        lock (Gate) context = Registered.GetValueOrDefault(id);
        return context?.Acquire() ?? throw new InvalidOperationException($"Context not active: {id}");
    }

    public static IReadOnlyList<ContextInfo> List()
    {
        List<ContextInfo> result;
        lock (Gate)
        {
            TrimHistory();
            result = [.. History.Values.Select(r => r.Info)];
            // 转共享和换代都在登记锁内进行，不能把同一环境转换前后的状态混在一次查询里。
            result.AddRange(Registered.Values.Select(c => c.Snapshot()));
        }
        result.Add(DefaultInfo());
        return result.OrderBy(c => c.Id).ToArray();
    }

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

    public static IReadOnlyList<ContextInfo> FindByAssembly(string name) => List()
        .Where(c => c.State != ContextState.Unloaded &&
                    c.Assemblies.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
        .ToArray();

    internal static AssemblyInfo Describe(Assembly assembly, AssemblyLoadContext? source)
    {
        var name = assembly.GetName();
        return new AssemblyInfo(name.Name!, name.Version?.ToString() ?? "", assembly.ManifestModule.ModuleVersionId,
            source is AssemblyContext.Loader loader ? loader.Owner.Id : DefaultId);
    }

    private static ContextInfo DefaultInfo()
    {
        var context = AssemblyLoadContext.Default;
        return new ContextInfo(DefaultId, ContextKind.Default, "process", 0, 0, ContextState.Active, false, 0,
            context.Assemblies.Select(a => Describe(a, context)).ToArray());
    }

    internal static void Detach(AssemblyContext context)
    {
        var loader = context.LoadContext;
        // 不观察借用的程序集。它们可以比当前环境活得更久。
        var retired = new Retired(context.Snapshot(), new WeakReference(loader, trackResurrection: true),
            loader.Assemblies.Select(a => new WeakReference(a, trackResurrection: true)).ToArray());
        lock (Gate)
        {
            Registered.Remove(context.Id);
            History[context.Id] = retired;
            TrimHistory();
        }
    }

    // 已回收的记录只保留最近一批。仍然存活的环境需要继续可查，不能把 Unload 当成回收成功。
    private static void TrimHistory()
    {
        if (History.Count <= HistoryLimit) return;
        var expired = History.Where(p => p.Value.Collected).Select(p => p.Key)
            .Order().Take(History.Count - HistoryLimit).ToArray();
        foreach (var id in expired) History.Remove(id);
    }

    private sealed record Retired(ContextInfo Last, WeakReference Loader, WeakReference[] Owned)
    {
        internal bool Collected => !Loader.IsAlive && !Owned.Any(a => a.IsAlive);
        internal ContextInfo Info => Collected ? Last with { State = ContextState.Unloaded } : Last;
    }
}

public sealed class ContextAccess : IDisposable
{
    private AssemblyContext? _context;

    internal ContextAccess(AssemblyContext context) => _context = context;

    public Assembly? Get(string name)
    {
        var context = _context ?? throw new ObjectDisposedException(nameof(ContextAccess));
        return context.LoadContext.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => Interlocked.Exchange(ref _context, null)?.Release();
}
