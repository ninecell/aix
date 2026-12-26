using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 按装载计划加载程序集并解析依赖，提供独立的代码执行环境。
// 注意：用完后调用 Dispose，避免直接卸载底层加载器。
public sealed class AssemblyContext : IDisposable
{
    // 保护环境状态、访问计数和已解析的依赖记录。
    private readonly Lock _gate;
    // 当前环境的角色、版本和生命周期状态。
    internal ContextInfo Info
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }
    // 本环境已从其他环境取得的程序集及其来源。
    private readonly Dictionary<string, AssemblyInfo> _bindings = new(StringComparer.OrdinalIgnoreCase);
    // 本环境借用的共享环境，按来源编号查找。
    private readonly Dictionary<long, ContextAccess> _sources = [];
    // 实际加载和卸载程序集的 .NET 加载器。
    private Loader? _loader;
    // 为本环境选定的程序集版本和依赖来源。
    private AssemblyPlan? _plan;
    // 尚未结束的访问次数，包括正在解析的依赖。
    private int _accesses;
    // 首次卸载失败的原因，重试成功后仍可查看。
    private string? _unloadFailure;

    // 按给定计划创建加载器，借用计划中指定的共享环境。
    internal AssemblyContext(ContextInfo info, AssemblyPlan plan)
    {
        // 临时环境可能在启动时转为共享，必须从创建时就和登记表共用一把锁。
        _gate = info.Kind == ContextKind.Service ? new Lock() : ContextRegistry.Gate;
        Info = info with { SharedIds = Array.AsReadOnly(plan.Sources.ToArray()) };
        _plan = plan;
        try
        {
            // 一个环境可能提供多个程序集，借用一次就能保证它在使用期间不会卸载。
            foreach (var id in Info.SharedIds) _sources.Add(id, ContextRegistry.Acquire(id));
            // 加载器名称不能随角色变化，当前角色以登记表为准。
            _loader = new Loader(this, $"{info.Owner}#{info.Id}");
            _loader.Unloading += OnUnloading;
        }
        catch
        {
            ReleaseSources();
            throw;
        }
    }

    // 当前装载环境的唯一编号。
    public long Id => Info.Id;
    // 当前环境的用途。
    internal ContextKind Kind => Info.Kind;
    // 返回当前环境的底层加载器。环境已释放时抛出异常。
    internal AssemblyLoadContext LoadContext => _loader ?? throw new ObjectDisposedException(nameof(AssemblyContext));

    // 按简单名加载并返回计划中的程序集，已加载时返回原实例。
    public Assembly Require(string name)
    {
        using var access = Acquire();
        var plan = _plan!;
        return plan.LoadExplicit(LoadContext, plan.RequireName(name));
    }

    // 按文件路径加载计划中的私有程序集。
    internal Assembly RequireFile(string file)
    {
        using var access = Acquire();
        var plan = _plan!;
        return plan.LoadExplicit(LoadContext, plan.RequireFile(file));
    }

    // 按名称、版本等信息加载程序集，并核对实际来源。
    internal Assembly LoadFromAssemblyName(AssemblyName name)
    {
        using var access = Acquire();
        return _plan!.LoadExplicit(LoadContext, name);
    }

    // 按简单名查找本环境已加载的私有程序集，未加载时返回 null。
    // 说明：此方法不会触发加载，也不查找其他环境中共享的程序集。
    public Assembly? Get(string name)
    {
        using var access = Acquire();
        return access.Get(name);
    }

    // 将 .NET 的程序集加载请求交给所属环境处理。
    internal sealed class Loader(AssemblyContext owner, string name) : AssemblyLoadContext(name, true)
    {
        // 管理此加载器的装载环境。
        internal AssemblyContext Owner => owner;
        // 按所属环境的装载计划解析运行时请求的依赖。
        protected override Assembly? Load(AssemblyName request) => owner.Resolve(request);
    }

    // 按装载计划解析运行时请求的依赖，返回对应的程序集实例。
    private Assembly? Resolve(AssemblyName name)
    {
        if (!string.IsNullOrEmpty(name.CultureName)) return null;
        AssemblyPlan plan;
        lock (_gate)
        {
            // 环境停止接受新访问后，已有的调用和卸载回调仍可能首次用到某个依赖。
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

    // 获取当前环境的状态、访问次数及已加载和借用的程序集信息。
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

    // 取得当前环境的访问凭证，防止使用期间卸载。
    // 注意：访问结束后必须释放凭证。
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

    // 检测外部直接发起的卸载，并将结果标为待确认。
    // 说明：收到卸载通知时，后续回调仍有可能失败。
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

    // 结束一次访问。如果这是最后一次访问，继续完成待处理的卸载或清理。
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

    // 发起卸载，记录失败原因，并在卸载回调结束后停止解析依赖。
    private void Unload()
    {
        // 卸载回调可能查询登记表或首次使用依赖，因此要保留计划和来源，在锁外执行回调。
        var loader = LoadContext;
        try { loader.Unload(); }
        catch (Exception e)
        {
            var error = e.GetType().FullName ?? e.GetType().Name;
            // 读取异常消息也可能触发正在卸载的代码，不能让它阻止重试。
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
            // 正在解析的依赖仍需要共享来源，等最后一次访问结束再解除借用。
            _plan = null;
            if (_accesses != 0) return;
        }
        Detach();
    }

    // 从登记表移除当前环境，并释放加载器引用和共享环境的访问凭证。
    private void Detach()
    {
        ContextRegistry.Detach(this);
        _loader = null;
        ReleaseSources();
    }

    // 归还所有共享环境的访问凭证，最后统一报告释放错误。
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

    // 将当前临时环境转为共享环境，保留原有加载器、依赖和访问计数。
    // 注意：调用前须持有登记表的锁。
    internal void MakeShared() => Info = Info with { Kind = ContextKind.Shared, Generation = 1 };

    // 将候选环境标记为正在使用。
    internal void Promote() => Info = Info with { State = ContextState.Active };

    // 用当前候选环境接替同一服务实例的旧环境。
    // 注意：这里只切换状态，旧环境的卸载回调要等提交完成、释放锁后再执行。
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

    // 停止接受新访问，开始退役。已经在退役或卸载时返回 false。
    // 注意：返回 true 时，调用者要在锁外调用 Release 继续清理。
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

    // 停止接受新访问，安排卸载当前环境。
    // 注意：如果还有访问未结束，此方法直接返回，由最后一个访问者发起卸载。
    public void Dispose()
    {
        if (BeginRetirement()) Release();
    }
}
