using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 指定一个装载环境使用哪些程序集，以及每个程序集从哪里加载。
// 说明：多个环境可以复用同一份计划，各自加载独立的私有程序集实例。
internal sealed class AssemblyPlan
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    // 装载器自身及其依赖的程序集名称，由默认环境提供。
    private static readonly Lazy<HashSet<string>> Infrastructure = new(FindInfrastructure);

    // 当前计划要独立加载的程序集，按简单名查找。
    private readonly Dictionary<string, Metadata> _private = new(NoCase);
    // 私有程序集的文件路径与简单名的对应关系。
    private readonly Dictionary<string, string> _names = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    // 当前计划借用的程序集及其来源。
    private readonly Dictionary<string, SharedSource> _shared = new(NoCase);
    // 更新计划时可沿用的全部共享契约，包括当前入口暂时没有引用的契约。
    private readonly IReadOnlyDictionary<string, SharedSource> _contracts;
    // 记录共享程序集的标识、来源环境编号和可用的文件内容。
    private sealed record SharedSource(AssemblyName Name, long Id, Guid Mvid, Metadata? Image);

    // 根据已加载的共享程序集创建计划，并检查提供方是否允许共享。
    private AssemblyPlan(IEnumerable<Assembly> shared, Assemblies? assemblies, Assembly? provider)
    {
        var allowed = provider is null ? AssemblyLoadContext.Default : AssemblyLoadContext.GetLoadContext(provider);
        foreach (var assembly in shared)
        {
            var identity = assembly.GetName();
            var name = identity.Name!;
            var source = AssemblyLoadContext.GetLoadContext(assembly);
            if (source != AssemblyLoadContext.Default)
            {
                if (source != allowed || source is not AssemblyContext.Loader loader)
                    throw new FileLoadException($"Cannot share a private assembly: {name}");
                loader.Owner.CheckSource(assembly);
            }
            if (IsDefault(name) && source != AssemblyLoadContext.Default)
                throw new FileLoadException($"Reserved assembly: {name}");
            var id = source is AssemblyContext.Loader origin ? origin.Owner.Id : ContextRegistry.DefaultId;
            var image = assemblies?.Get(name);
            var binding = new SharedSource(identity, id, assembly.ManifestModule.ModuleVersionId, image);
            if (!_shared.TryAdd(name, binding) && _shared[name].Id != id)
                throw new FileLoadException($"Conflicting shared assembly: {name}");
        }
        _contracts = _shared;
    }

    // 沿用原计划的契约范围，创建一份尚未选择依赖的计划。
    private AssemblyPlan(IReadOnlyDictionary<string, SharedSource> contracts)
    {
        _contracts = contracts;
    }

    // 创建独立环境，实例编号和代次仅用于标识创建者管理的同一系列环境。
    internal AssemblyContext CreateContext(string contextName, long instanceId = 0, long generation = 0) =>
        ContextRegistry.Create(this, contextName, (instanceId, generation));

    // 为指定环境准备下一代。只有现役环境可以被替换。
    internal AssemblyContext CreateCandidate(AssemblyContext previous, long generation)
    {
        var active = previous.Info;
        if (active.State != ContextState.Active || generation <= active.Generation)
            throw new InvalidOperationException($"Invalid context generation: {active.Id} -> {generation}");
        return ContextRegistry.Create(this, active.Name, (active.InstanceId, generation), active.Id);
    }

    // 读取指定文件，创建并校验装载计划。
    // 注意：必须列出入口所需的全部私有依赖。
    internal static AssemblyPlan FromFiles(IEnumerable<string> files, params Assembly[] shared) =>
        FromFiles(files, shared, provider: null);

    // 从指定文件建立计划，允许复用 provider 所在环境中明确列出的契约。
    internal static AssemblyPlan FromFiles(IEnumerable<string> files, IEnumerable<Assembly> shared, Assembly? provider)
    {
        var plan = new AssemblyPlan(shared, null, provider);
        foreach (var file in files)
        {
            var path = Path.GetFullPath(file);
            if (plan._names.ContainsKey(path)) continue;
            var meta = Metadata.Read(path);
            var name = meta.Identity.Name;
            if (IsDefault(name) || plan._shared.ContainsKey(name))
                throw new FileLoadException($"Assembly cannot be private: {name}");
            plan.Add(meta);
        }
        plan.Validate();
        return plan;
    }

    // 从指定的程序集集合中选取入口及其下行依赖，生成装载计划。
    // 说明：共享程序集的依赖由提供方负责，不再复制到当前计划中。
    internal static AssemblyPlan FromSnapshot(Assemblies assemblies, IEnumerable<string> files, params Assembly[] shared) =>
        FromSnapshot(assemblies, files, shared, provider: null);

    // 从集合中建立计划。除默认环境外，只接受来自指定提供方的契约。
    internal static AssemblyPlan FromSnapshot(Assemblies assemblies, IEnumerable<string> files,
        IEnumerable<Assembly> shared, Assembly? provider)
    {
        var plan = new AssemblyPlan(shared, assemblies, provider);
        plan.SelectDependencies(assemblies, files);
        return plan;
    }

    // 沿入口程序集的引用逐层查找依赖，并检查选定的版本是否满足要求。
    private void SelectDependencies(Assemblies assemblies, IEnumerable<string> files)
    {
        var queue = new Queue<Metadata>();
        foreach (var file in files)
        {
            var root = assemblies.GetByFile(Path.GetFullPath(file))
                       ?? throw new FileLoadException($"assembly metadata not loaded: '{file}'");
            if (IsPrivateSource(root)) queue.Enqueue(root);
        }
        while (queue.TryDequeue(out var meta))
        {
            if (IsPrivate(meta.Identity.Name)) continue;
            Add(meta);
            foreach (var reference in meta.Refs)
            {
                var name = reference.Name;
                var dependency = assemblies.Get(name);
                if (dependency is not null)
                {
                    if (IsPrivateSource(dependency)) queue.Enqueue(dependency);
                }
                else if (!_shared.ContainsKey(name) && !IsDefault(name))
                    throw new FileLoadException($"Missing dependency '{name}' of '{meta.Identity.Name}'");
            }
        }
        Validate();
    }

    // 判断程序集是否需要独立加载。若由其他环境提供，则核对实际来源和模块版本。
    private bool IsPrivateSource(Metadata root)
    {
        var name = root.Identity.Name;
        if (_shared.TryGetValue(name, out var source))
        {
            CheckIdentity(root.Name, source.Name);
            if (root.Guid != source.Mvid) throw new FileLoadException($"Shared assembly file changed: {root.Dll}");
            return false;
        }
        if (!IsDefault(name)) return true;
        if (!Defaults.Taken(root.Dll) || LoadDefault(root.Name).ManifestModule.ModuleVersionId != root.Guid)
            throw new FileLoadException($"Default assembly mismatch: {root.Dll}");
        return false;
    }

    // 把私有程序集加入计划，并记录文件路径和程序集名的对应关系。
    private void Add(Metadata meta)
    {
        var name = meta.Identity.Name;
        if (!_private.TryAdd(name, meta)) throw new FileLoadException($"Duplicate private assembly: {name}");
        _names.Add(meta.Dll, name);
    }

    // 判断指定程序集是否由本环境独立加载。
    public bool IsPrivate(string name) => _private.ContainsKey(name);

    // 为指定入口单独生成一份计划，只选取该入口需要的私有程序集和共享来源。
    // 说明：复用已有文件内容，不重新读盘。
    public AssemblyPlan ForEntry(string name)
    {
        if (!IsPrivate(name)) throw new FileLoadException($"Unknown entry assembly: {name}");
        var result = new AssemblyPlan(_contracts);
        var pending = new Queue<string>([name]);
        while (pending.TryDequeue(out var key))
        {
            if (_shared.TryGetValue(key, out var source))
            {
                result._shared.TryAdd(key, source);
                continue;
            }
            if (!_private.TryGetValue(key, out var meta) || result.IsPrivate(key)) continue;
            result.Add(meta);
            foreach (var dependency in meta.Refs) pending.Enqueue(dependency.Name);
        }
        return result;
    }

    // 根据本次改动生成新的程序集集合及入口装载计划。
    // 注意：未改动的文件沿用本计划中的版本，新增的私有依赖必须一并提供。
    internal (Assemblies Assemblies, AssemblyPlan Plan) Update(string entry, IEnumerable<string> files)
    {
        var previous = new Assemblies(_private.Values);
        var changes = files.ToArray();
        var next = previous.Update(changes);
        foreach (var item in next)
        {
            var name = item.Identity.Name;
            if (_contracts.ContainsKey(name) || IsDefault(name))
                throw new FileLoadException($"Cannot update a shared assembly: {name}");
        }

        var contracts = _contracts.Values.Select(source => source.Image).OfType<Metadata>();
        var combined = new Assemblies(next.Concat(contracts));
        var root = next.Find(entry);
        var plan = new AssemblyPlan(_contracts);
        foreach (var pair in _contracts) plan._shared.Add(pair.Key, pair.Value);
        plan.SelectDependencies(combined, [root.Dll]);
        // 不能把入口用不到的文件当作更新成功，否则下一次更新时会找不到它。
        foreach (var file in changes)
            if (!plan._names.ContainsKey(Path.GetFullPath(file)))
                throw new FileLoadException($"Assembly not used by '{entry}': {file}");
        return (combined, plan.ForEntry(entry));
    }

    // 查找装载器自身及其依赖的程序集名称。
    // 说明：这些依赖由当前运行的装载器决定，不随业务版本变化。
    private static HashSet<string> FindInfrastructure()
    {
        var root = typeof(ContextRegistry).Assembly;
        var names = new HashSet<string>(NoCase) { root.GetName().Name! };
        var pending = new Queue<AssemblyName>(root.GetReferencedAssemblies());
        while (pending.TryDequeue(out var reference))
        {
            var name = reference.Name!;
            if (RuntimeAssets.Contains(name) || !names.Add(name)) continue;
            if (!Defaults.IsFrameworkName(name)) throw new FileLoadException($"Missing loader dependency: {name}");
            foreach (var child in LoadDefault(reference).GetReferencedAssemblies()) pending.Enqueue(child);
        }
        return names;
    }

    // 判断指定名称是否属于 .NET 运行时或装载器的基础程序集。
    internal static bool IsDefault(string name) => RuntimeAssets.Contains(name) || Infrastructure.Value.Contains(name);

    // 从默认环境加载程序集，核对来源和程序集标识。
    private static Assembly LoadDefault(AssemblyName request)
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyName(request);
        if (AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
            throw new FileLoadException($"Default assembly mismatch: {request}");
        CheckIdentity(request, assembly.GetName());
        return assembly;
    }

    // 检查所有私有程序集的直接依赖是否齐全、版本是否兼容。
    private void Validate()
    {
        foreach (var meta in _private.Values)
        foreach (var reference in meta.Refs)
        {
            var name = reference.Name!;
            var actual = _private.GetValueOrDefault(name)?.Name ?? _shared.GetValueOrDefault(name)?.Name;
            if (actual is not null) CheckIdentity(reference.ToAssemblyName(), actual);
            else if (IsDefault(name) && Defaults.IsFrameworkName(name)) LoadDefault(reference.ToAssemblyName());
            else throw new FileLoadException($"Missing dependency '{name}' of '{meta.Identity.Name}'");
        }
    }

    // 检查程序集名称是否匹配、版本是否满足最低要求，以及请求指定的公钥令牌是否一致。
    internal static void CheckIdentity(AssemblyName request, AssemblyName actual)
    {
        var token = request.GetPublicKeyToken();
        if (!NoCase.Equals(request.Name, actual.Name) || actual.Version < request.Version ||
            (token is { Length: > 0 } && !token.SequenceEqual(actual.GetPublicKeyToken() ?? [])))
            throw new FileLoadException($"Assembly mismatch: '{request}' resolved to '{actual}'");
    }

    // 列出本计划要借用的环境编号，不含无需借用的默认环境。
    internal IEnumerable<long> Sources => _shared.Values.Select(s => s.Id)
        .Where(id => id != ContextRegistry.DefaultId).Distinct();

    // 按简单名获取计划中的程序集标识，未列入计划时抛出异常。
    internal AssemblyName RequireName(string name)
    {
        if (_private.TryGetValue(name, out var meta)) return meta.Name;
        if (_shared.TryGetValue(name, out var shared)) return shared.Name;
        throw new FileLoadException($"Assembly not in plan: '{name}'");
    }

    // 按文件路径获取私有程序集的标识，未列入计划时抛出异常。
    internal AssemblyName RequireFile(string file)
    {
        if (!_names.TryGetValue(Path.GetFullPath(file), out var name))
            throw new FileLoadException($"Assembly not in plan: '{file}'");
        return _private[name].Name;
    }

    // 加载调用方指定的程序集，核对实际来源和模块版本后返回。
    // 说明：运行时可能直接返回缓存的实例，跳过依赖解析时的检查。
    internal Assembly LoadExplicit(AssemblyLoadContext context, AssemblyName request)
    {
        var assembly = context.LoadFromAssemblyName(request);
        CheckIdentity(request, assembly.GetName());
        var name = request.Name!;
        var source = AssemblyLoadContext.GetLoadContext(assembly);
        if (_private.TryGetValue(name, out var meta))
        {
            if (source == context && assembly.ManifestModule.ModuleVersionId == meta.Guid) return assembly;
        }
        else if (_shared.TryGetValue(name, out var shared))
        {
            var matches = shared.Id == ContextRegistry.DefaultId
                ? source == AssemblyLoadContext.Default
                : source is AssemblyContext.Loader loader && loader.Owner.Id == shared.Id;
            if (matches && assembly.ManifestModule.ModuleVersionId == shared.Mvid) return assembly;
        }
        else if (IsDefault(name) && source == AssemblyLoadContext.Default) return assembly;
        throw new FileLoadException($"Loaded assembly does not match the plan: {request}");
    }

    // 按计划解析依赖：私有程序集从内存加载，其他程序集从指定的共享环境或默认环境取得。
    internal Assembly Load(AssemblyLoadContext context, AssemblyName request, IReadOnlyDictionary<long, ContextAccess> sources)
    {
        var name = request.Name!;
        if (_private.TryGetValue(name, out var meta))
        {
            CheckIdentity(request, meta.Name);
            using var stream = meta.OpenStream();
            return context.LoadFromStream(stream);
        }
        if (_shared.TryGetValue(name, out var shared))
        {
            CheckIdentity(request, shared.Name);
            if (shared.Id == ContextRegistry.DefaultId) return LoadDefault(shared.Name);
            return sources[shared.Id].Get(name) ?? throw new FileLoadException($"Shared assembly unavailable: {name}");
        }
        if (IsDefault(name)) return LoadDefault(request);
        throw new FileLoadException($"Assembly not declared: {request}");
    }
}
