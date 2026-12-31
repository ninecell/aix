using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 按装载计划加载程序集并解析依赖，提供独立的代码执行环境。
// 注意：用完后调用 Dispose，避免直接卸载底层加载器。
public sealed class AssemblyContext : IDisposable
{
    // 保护环境状态、访问计数和已解析的依赖记录。
    private readonly Lock _gate = new();
    // 当前环境的身份和生命周期状态。
    internal ContextInfo Info
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }
    // 本环境按计划装入的私有程序集，不包括外部直接放进加载器缓存的实例。
    private readonly PrivateAssemblies _owned = new();
    // 本环境已从其他环境取得的程序集及其来源。
    private readonly Dictionary<string, AssemblyInfo> _bindings = new(StringComparer.OrdinalIgnoreCase);
    // 按环境编号保存已取得的借用凭证，直到本环境卸载后才归还。
    private readonly Dictionary<long, ContextAccess> _sources = [];
    // 实际加载和卸载程序集的 .NET 加载器。
    private Loader? _loader;
    // 为本环境选定的程序集版本和依赖来源。
    private AssemblyPlan? _plan;
    // 是否允许对外导出程序集和按编号借用本环境。
    private bool _allowSharing;
    // 受限环境只接受同一范围的借用，直到整个范围公开。
    private readonly SharingScope? _scope;
    // 尚未结束的访问次数，包括正在解析的依赖。
    private int _accesses;
    // 是否已请求释放环境。仅停止新访问时，即使已有借用全部归还也不发起卸载。
    private bool _disposed;
    // 首次卸载失败的原因，重试成功后仍可查看。
    private string? _unloadFailure;

    // 按给定计划创建加载器，借用计划中指定的共享环境。
    internal AssemblyContext(ContextInfo info, AssemblyPlan plan, bool allowSharing, SharingScope? scope)
    {
        _scope = scope;
        _allowSharing = allowSharing;
        Info = info with { SharedIds = Array.AsReadOnly(plan.Sources.ToArray()) };
        _plan = plan;
        try
        {
            // 一个环境可能提供多个程序集，借用一次就能保证它在使用期间不会卸载。
            foreach (var id in Info.SharedIds) _sources.Add(id, ContextRegistry.Acquire(id, scope));
            _loader = new Loader(this, $"{info.Name}#{info.Id}");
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
    // 创建时指定的环境名，供日志和诊断使用。
    public string Name => Info.Name;
    // 本环境用于加载和卸载程序集的 .NET 加载器。
    // 注意：环境清理完毕后再访问此属性会抛出异常。
    internal AssemblyLoadContext LoadContext => _loader ?? throw new ObjectDisposedException(nameof(AssemblyContext));

    // 按简单名取得计划中的私有或共享程序集；尚未加载时按计划加载。
    // 注意：名称未列入计划时抛出异常，不会自动搜索其他文件。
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

    // 按简单名查找已加载到本环境的程序集，未找到时返回 null。
    // 说明：不触发加载，也不返回从其他环境借用的程序集。
    public Assembly? Get(string name)
    {
        using var access = Acquire();
        return access.Get(name);
    }

    /// <summary>导出本环境的私有程序集，供其他环境复用同一实例。</summary>
    /// <param name="name">程序集简单名，不带目录和 .dll 后缀。</param>
    /// <returns>可传给 Plan 或 CreateContext 的导出描述，不是已加载的程序集。</returns>
    /// <remarks>不触发装载，也不转借从其他环境取得的程序集。</remarks>
    public AssemblyExport Export(string name) => Export(name, null);

    // 检查提供方的共享权限，禁止通过其他范围导出未公开的程序集。
    internal AssemblyExport Export(string name, SharingScope? scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var access = Acquire(shared: true, scope);
        return new AssemblyExport(Id, _plan!.Owned(name));
    }

    // 为已有借用者加载本环境的私有程序集。
    // 说明：即使本环境已停止接受新借用，原借用者仍可首次加载依赖。
    internal Assembly LoadForBorrower(string name)
    {
        // 借用结束前不会清除计划或释放加载器。
        return _owned.Load(LoadContext, _plan!.Owned(name));
    }

    // 导出已装载的契约，拒绝绕过本环境装载计划的同名副本。
    internal AssemblyExport ExportLoaded(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? throw new FileLoadException("Missing assembly name");
        var export = Export(name);
        _owned.Check(assembly);
        return export;
    }

    // 本环境专用的可回收加载器，负责将 .NET 的依赖解析请求交给所属环境按计划处理。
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
            // .NET 的按名解析请求包含简单名。
            if (plan.IsPrivate(name.Name!))
            {
                var image = plan.Owned(name.Name!);
                AssemblyPlan.CheckIdentity(name, image.Name);
                return _owned.Load(LoadContext, image);
            }

            var assembly = plan.LoadShared(name, _sources);
            var binding = ContextRegistry.Describe(assembly, AssemblyLoadContext.GetLoadContext(assembly));
            lock (_gate) _bindings[binding.Name] = binding;
            return assembly;
        }
        finally { Release(); }
    }

    // 为状态查询和卸载历史生成诊断快照，不保留加载器或程序集实例的引用。
    internal ContextInfo Snapshot(bool includePlan = false)
    {
        var loader = _loader;
        var owned = loader?.Assemblies.Select(a => ContextRegistry.Describe(a, loader)).ToList() ?? [];
        lock (_gate)
        {
            owned.AddRange(_bindings.Values);
            return Info with
            {
                ActiveAccesses = _accesses,
                AllowsSharing = Info.State == ContextState.Active && (_allowSharing || _scope?.Allows(null) == true),
                Assemblies = owned.AsReadOnly(),
                Planned = includePlan && _plan is not null ? _plan.Describe(Id) : []
            };
        }
    }

    // 取得访问凭证，在归还凭证前推迟卸载。
    // 说明：对外导出或借用时传入 shared: true，另外检查本环境是否允许共享。
    internal ContextAccess Acquire(bool shared = false, SharingScope? scope = null)
    {
        lock (_gate)
        {
            if (Info.State != ContextState.Active)
                throw new ObjectDisposedException(nameof(AssemblyContext));
            if (shared && !_allowSharing && _scope?.Allows(scope) != true)
                throw new FileLoadException($"Context does not allow sharing: {Id}");
            _accesses++;
            return new ContextAccess(this);
        }
    }

    // 记录绕过 Dispose 直接卸载加载器的情况，标记为 UnloadFailed，等待确认。
    // 说明：收到卸载通知不等于卸载成功，后续回调仍可能失败。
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
            unload = _disposed && Info.State == ContextState.Retiring;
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
        _owned.Clear();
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

    // 锁定环境状态，防止检查和调整访问权限期间发生退役。
    // 注意：同时锁定多个环境时按编号递增取锁。持锁期间不得装载、卸载或执行外部回调。
    internal Lock.Scope LockState() => _gate.EnterScope();

    // 允许其他环境借用本环境提供的程序集。
    internal void AllowSharing()
    {
        lock (_gate)
        {
            if (Info.State != ContextState.Active)
                throw new InvalidOperationException($"Context not active: {Id}");
            if (_scope is not null) throw new InvalidOperationException("Publish the sharing scope instead");
            _allowSharing = true;
        }
    }

    // 停止接受新访问，保留已有借用。
    // 注意：仍需调用 Dispose 才会发起卸载。
    internal void StopAccepting()
    {
        lock (_gate)
        {
            if (Info.State != ContextState.Active)
                throw new InvalidOperationException($"Context not active: {Id}");
            Info = Info with { State = ContextState.Retiring };
        }
    }

    // 重新发起上次失败的卸载。
    internal void RetryUnload() => Retire(retry: true);

    // 停止接受新访问，并在已有访问全部结束后发起卸载。
    // 注意：仍有访问时此方法立即返回，最后一次归还凭证时才发起卸载。返回不代表环境已被回收。
    public void Dispose() => Retire(retry: false);

    // 请求释放环境或重试失败的卸载。仍有访问时推迟卸载，否则在锁外执行卸载回调。
    private void Retire(bool retry)
    {
        lock (_gate)
        {
            if (retry && Info.State != ContextState.UnloadFailed)
                throw new InvalidOperationException($"No failed unload to retry: {Id}");
            if (_disposed && Info.State != ContextState.UnloadFailed) return;
            _disposed = true;
            if (_accesses != 0)
            {
                Info = Info with { State = ContextState.Retiring };
                return;
            }
            Info = Info with { State = ContextState.Unloading, UnloadError = _unloadFailure };
        }
        Unload();
    }
}
