using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 管理一个执行环境。显式装载只返回符合计划的程序集，不限制调用方另行取得原始加载器后的操作。
public sealed class AssemblyContext : IDisposable
{
    private readonly Lock _gate;
    // Kind 可以在节点启动时改变，装载计划在锁外读取的也必须是完整的最新快照。
    internal ContextInfo Info
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }
    private readonly Dictionary<string, AssemblyInfo> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, ContextAccess> _sources = [];
    private Loader? _loader;
    private AssemblyPlan? _plan;
    private int _accesses;
    private string? _unloadFailure;

    internal AssemblyContext(ContextInfo info, AssemblyPlan plan)
    {
        // 临时环境可以转为共享，必须从创建起就与登记表使用同一把锁。服务环境仍各自加锁。
        _gate = info.Kind == ContextKind.Service ? new Lock() : ContextRegistry.Gate;
        Info = info with { SharedIds = Array.AsReadOnly(plan.Sources.ToArray()) };
        _plan = plan;
        try
        {
            // 同一来源只借用一次，最后一个子环境退出前，提供共享契约的环境不能先行卸载。
            foreach (var id in Info.SharedIds) _sources.Add(id, ContextRegistry.Acquire(id));
            // 加载器的名字不可变，角色可能变化，查询角色以登记表为准。
            _loader = new Loader(this, $"{info.Owner}#{info.Id}");
            _loader.Unloading += OnUnloading;
        }
        catch
        {
            ReleaseSources();
            throw;
        }
    }

    public long Id => Info.Id;
    internal ContextKind Kind => Info.Kind;
    internal AssemblyLoadContext LoadContext => _loader ?? throw new ObjectDisposedException(nameof(AssemblyContext));

    // 按程序集简单名加载。重复调用返回这个环境已经使用的实例。
    public Assembly Require(string name)
    {
        using var access = Acquire();
        var plan = _plan!;
        return plan.LoadExplicit(LoadContext, plan.RequireName(name));
    }

    internal Assembly RequireFile(string file)
    {
        using var access = Acquire();
        var plan = _plan!;
        return plan.LoadExplicit(LoadContext, plan.RequireFile(file));
    }

    internal Assembly LoadFromAssemblyName(AssemblyName name)
    {
        using var access = Acquire();
        return _plan!.LoadExplicit(LoadContext, name);
    }

    // 只查本环境实际拥有的程序集，不触发加载，也不搜索其他环境。
    public Assembly? Get(string name)
    {
        using var access = Acquire();
        return access.Get(name);
    }

    internal sealed class Loader(AssemblyContext owner, string name) : AssemblyLoadContext(name, true)
    {
        internal AssemblyContext Owner => owner;
        protected override Assembly? Load(AssemblyName request) => owner.Resolve(request);
    }

    private Assembly? Resolve(AssemblyName name)
    {
        if (!string.IsNullOrEmpty(name.CultureName)) return null;
        AssemblyPlan plan;
        lock (_gate)
        {
            // 退役期间已有的访问仍可能首次解析依赖，不能阻断它们完成。
            plan = _plan ?? throw new ObjectDisposedException(nameof(AssemblyContext));
            _accesses++;
        }
        try
        {
            var assembly = plan.Load(LoadContext, name, _sources);
            var source = AssemblyLoadContext.GetLoadContext(assembly);
            if (source != _loader)
            {
                var binding = ContextRegistry.Describe(assembly, source);
                lock (_gate) _bindings[binding.Name] = binding;
            }
            return assembly;
        }
        finally { Release(); }
    }

    internal ContextInfo Snapshot()
    {
        var loader = _loader;
        var owned = loader?.Assemblies.Select(a => ContextRegistry.Describe(a, loader)).ToList() ?? [];
        lock (_gate)
        {
            owned.AddRange(_bindings.Values);
            return Info with { ActiveAccesses = _accesses, Assemblies = owned.AsReadOnly() };
        }
    }

    internal ContextAccess Acquire()
    {
        lock (_gate)
        {
            if (Info.State is not (ContextState.Active or ContextState.Candidate))
                throw new ObjectDisposedException(nameof(AssemblyContext));
            _accesses++;
            return new ContextAccess(this);
        }
    }

    // 从程序集也能拿到加载器。外部直接调用 Unload 时，后续回调仍可能抛错，不能据此确认成功。
    private void OnUnloading(AssemblyLoadContext loader)
    {
        lock (_gate)
        {
            if (Info.State == ContextState.Unloading) return;
            Info = Info with
            {
                State = ContextState.UnloadFailed,
                UnloadError = "External unload not confirmed. Call Dispose or RetryUnload to finish retirement."
            };
        }
    }

    internal void Release()
    {
        bool unload;
        lock (_gate)
        {
            if (--_accesses != 0) return;
            unload = Info.State == ContextState.Retiring;
            if (unload)
                Info = Info with { State = ContextState.Unloading, UnloadError = _unloadFailure };
            else if (Info.State != ContextState.Unloading || _plan is not null)
                return;
        }

        if (unload) Unload();
        else Detach();
    }

    private void Unload()
    {
        // 卸载回调可能首次使用下行依赖，也可能查询登记表。保留计划和来源，不持锁调用。
        var loader = LoadContext;
        try { loader.Unload(); }
        catch (Exception e)
        {
            var error = e.GetType().FullName ?? e.GetType().Name;
            // Message 也可能由正在卸载的代码实现，诊断失败不能阻断重试。
            try { error += $": {e.Message}"; }
            catch { }
            lock (_gate)
            {
                _unloadFailure ??= error;
                Info = Info with { State = ContextState.UnloadFailed, UnloadError = error };
            }
            throw;
        }
        lock (_gate)
        {
            // 关闭解析入口。若仍有并发解析，最后一次 Release 负责解除借用。
            _plan = null;
            if (_accesses != 0) return;
        }
        Detach();
    }

    private void Detach()
    {
        ContextRegistry.Detach(this);
        _loader = null;
        ReleaseSources();
    }

    private void ReleaseSources()
    {
        List<Exception>? errors = null;
        foreach (var source in _sources.Values)
        {
            try { source.Dispose(); }
            catch (Exception e) { (errors ??= []).Add(e); }
        }
        _sources.Clear();
        if (errors is not null) throw new AggregateException(errors);
    }

    // 调用方持有登记锁；原加载器、依赖和访问计数不变。
    internal void MakeShared() => Info = Info with { Kind = ContextKind.Shared, Generation = 1 };

    internal void Promote() => Info = Info with { State = ContextState.Active };

    // 只切换登记状态，旧代的卸载回调必须等服务名册提交、退出锁之后才能执行。
    internal void ReplaceService(AssemblyContext previous)
    {
        lock (ContextRegistry.Gate)
        lock (previous._gate)
        lock (_gate)
        {
            if (Kind != ContextKind.Service || Info.State != ContextState.Candidate ||
                Info.ReplacesId != previous.Id || previous.Info.State != ContextState.Active)
                throw new InvalidOperationException($"Invalid service replacement: {previous.Id} -> {Id}");
            previous.BeginRetirement();
            Promote();
        }
    }

    // 切换时先在登记表锁内关闭入口，出锁后再 Release，避免在锁内触发卸载回调。
    internal bool BeginRetirement(bool retry = false)
    {
        lock (_gate)
        {
            if (retry && Info.State != ContextState.UnloadFailed)
                throw new InvalidOperationException($"No failed unload to retry: {Id}");
            if (Info.State is ContextState.Retiring or ContextState.Unloading) return false;
            Info = Info with { State = ContextState.Retiring };
            _accesses++;
            return true;
        }
    }

    public void Dispose()
    {
        if (BeginRetirement()) Release();
    }
}
