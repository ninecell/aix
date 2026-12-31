using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 按编号管理进程中的装载环境，提供环境创建、状态查询和卸载重试。
internal static class ContextRegistry
{
    // 默认装载环境的固定编号。
    internal const long DefaultId = 1;

    // 开始清理卸载历史的条数阈值。未确认回收的记录不会删除，因此总数可能超过此值。
    private const int HistoryLimit = 128;

    // 最近分配的环境编号。
    private static long _lastId = DefaultId;

    // 保护环境登记、查询和卸载记录。
    private static readonly Lock Gate = new();

    // 仍在管理的装载环境，包括尚未完成卸载的环境。
    private static readonly Dictionary<long, AssemblyContext> Registered = [];

    // 已发起卸载的环境记录，用于查询最后状态和确认回收。
    private static readonly Dictionary<long, Retired> History = [];

    // 为新环境分配唯一编号和诊断名称，供登记前关联该环境的信息。
    internal static ContextIdentity NewIdentity(string contextName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextName);
        return new ContextIdentity(Interlocked.Increment(ref _lastId), contextName);
    }

    // 按计划创建并登记独立环境。
    // 说明：未公开的环境只能在指定范围内共享。没有指定范围时禁止共享。
    internal static AssemblyContext Create(AssemblyPlan plan, ContextIdentity identity, bool allowSharing,
        SharingScope? scope = null)
    {
        var info = new ContextInfo(identity, ContextState.Active, true, 0, []);
        if (scope is not null && allowSharing) throw new ArgumentException("Scoped context cannot be public");
        scope?.BeginCreation();
        AssemblyContext context;
        bool accepted;
        try
        {
            // 借用失败时可能执行卸载回调，不能持有登记锁或范围锁。
            context = new AssemblyContext(info, plan, allowSharing, scope);
            lock (Gate) Registered.Add(identity.Id, context);
        }
        finally { accepted = scope?.EndCreation() ?? true; }
        if (accepted) return context;
        context.Dispose();
        throw new InvalidOperationException("Sharing scope cancelled");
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

        context.RetryUnload();
    }

    // 按编号借用允许共享的活动环境，返回访问凭证。
    // 注意：用完程序集及其反射对象后再释放凭证。
    public static ContextAccess Acquire(long id, SharingScope? scope = null)
    {
        AssemblyContext? context;
        lock (Gate)
        {
            context = Registered.GetValueOrDefault(id);
        }

        return context?.Acquire(shared: true, scope) ?? throw new InvalidOperationException($"Context not active: {id}");
    }

    // 按编号列出默认环境、已登记的环境和保留的卸载记录。
    public static IReadOnlyList<ContextInfo> List()
    {
        List<ContextInfo> result;
        lock (Gate)
        {
            TrimHistory();
            result = [.. History.Values.Select(r => r.Info)];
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

        return context?.Snapshot(includePlan: true);
    }

    // 按简单名列出实际加载或使用过该程序集、尚未确认回收的环境。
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
        return new ContextInfo(new ContextIdentity(DefaultId, "Default"), ContextState.Active, false, 0,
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

        // 供卸载历史查询的环境快照。加载器和私有程序集都已回收时才显示 Unloaded。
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

    // 通过已有借用按需加载提供方的私有程序集，即使提供方已停止接受新借用。
    internal Assembly Resolve(string name)
    {
        var context = _context ?? throw new ObjectDisposedException(nameof(ContextAccess));
        return context.LoadForBorrower(name);
    }

    // 按简单名查询提供方已加载到自身环境的程序集，未找到时返回 null。
    public Assembly? Get(string name)
    {
        var context = _context ?? throw new ObjectDisposedException(nameof(ContextAccess));
        return context.LoadContext.Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
