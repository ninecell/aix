using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 固定一次装载可用的内容。同一份计划可以创建多个环境，私有程序集只共享扫描结果。
internal sealed class AssemblyPlan
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    private static readonly Lazy<HashSet<string>> Infrastructure = new(FindInfrastructure);

    private readonly Dictionary<string, Metadata> _private = new(NoCase);
    private readonly Dictionary<string, string> _names = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, SharedSource> _shared = new(NoCase);
    // 换代时仍按原来的契约解析。只保留来源编号和契约文件，不保存运行中的程序集或整个启动集合。
    private readonly IReadOnlyDictionary<string, SharedSource> _contracts;
    private sealed record SharedSource(AssemblyName Name, long Id, Guid Mvid, Metadata? Image);

    private AssemblyPlan(IEnumerable<Assembly> shared, Assemblies? assemblies = null)
    {
        foreach (var assembly in shared)
        {
            var identity = assembly.GetName();
            var name = identity.Name!;
            var source = AssemblyLoadContext.GetLoadContext(assembly);
            if (source != AssemblyLoadContext.Default && source is not AssemblyContext.Loader { Owner.Kind: ContextKind.Shared })
                throw new FileLoadException($"Cannot share a private assembly: {name}");
            if (IsDefault(name) && source != AssemblyLoadContext.Default)
                throw new FileLoadException($"Reserved assembly: {name}");
            var id = source is AssemblyContext.Loader loader ? loader.Owner.Id : ContextRegistry.DefaultId;
            var image = assemblies?.Get(name);
            var binding = new SharedSource(identity, id, assembly.ManifestModule.ModuleVersionId, image);
            if (!_shared.TryAdd(name, binding) && _shared[name].Id != id)
                throw new FileLoadException($"Conflicting shared assembly: {name}");
        }
        _contracts = _shared;
    }

    private AssemblyPlan(IReadOnlyDictionary<string, SharedSource> contracts)
    {
        _contracts = contracts;
    }

    internal AssemblyContext CreateContext(string name) => ContextRegistry.CreateTemporary(name, this);

    // 独立输入不修改部署名册，适合准备同名的新版本。所有私有依赖都要显式给出。
    public static AssemblyPlan FromFiles(IEnumerable<string> files, params Assembly[] shared)
    {
        var plan = new AssemblyPlan(shared);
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

    // 入口和下行依赖必须来自同一份快照。遇到共享程序集就停，不再收集它的依赖。
    public static AssemblyPlan FromSnapshot(Assemblies assemblies, IEnumerable<string> files, params Assembly[] shared)
    {
        var plan = new AssemblyPlan(shared, assemblies);
        plan.SelectDependencies(assemblies, files);
        return plan;
    }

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

    // 入口和间接引用同样要核对，否则扫描可能读到新契约而执行时借到旧契约。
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

    private void Add(Metadata meta)
    {
        var name = meta.Identity.Name;
        if (!_private.TryAdd(name, meta)) throw new FileLoadException($"Duplicate private assembly: {name}");
        _names.Add(meta.Dll, name);
    }

    public bool IsPrivate(string name) => _private.ContainsKey(name);

    // 从已核对的内容选取入口及其下行依赖，不再读取磁盘，也不复制程序集字节。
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

    // 更新从这份计划选中的文件开始，不回到启动版本。新增私有依赖必须随更新提供。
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
        // 更新文件必须实际被入口使用，不能向调用者报告成功后又丢弃它。
        foreach (var file in changes)
            if (!plan._names.ContainsKey(Path.GetFullPath(file)))
                throw new FileLoadException($"Assembly not used by '{entry}': {file}");
        return (combined, plan.ForEntry(entry));
    }

    // 引导依赖由进程里实际运行的装载器决定，不随部署快照变动，也不保留旧快照的内容。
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

    internal static bool IsDefault(string name) => RuntimeAssets.Contains(name) || Infrastructure.Value.Contains(name);

    private static Assembly LoadDefault(AssemblyName request)
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyName(request);
        if (AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
            throw new FileLoadException($"Default assembly mismatch: {request}");
        CheckIdentity(request, assembly.GetName());
        return assembly;
    }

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

    internal static void CheckIdentity(AssemblyName request, AssemblyName actual)
    {
        var token = request.GetPublicKeyToken();
        if (!NoCase.Equals(request.Name, actual.Name) || actual.Version < request.Version ||
            (token is { Length: > 0 } && !token.SequenceEqual(actual.GetPublicKeyToken() ?? [])))
            throw new FileLoadException($"Assembly mismatch: '{request}' resolved to '{actual}'");
    }

    internal IEnumerable<long> Sources => _shared.Values.Select(s => s.Id)
        .Where(id => id != ContextRegistry.DefaultId).Distinct();

    internal AssemblyName RequireName(string name)
    {
        if (_private.TryGetValue(name, out var meta)) return meta.Name;
        if (_shared.TryGetValue(name, out var shared)) return shared.Name;
        throw new FileLoadException($"Assembly not in plan: '{name}'");
    }

    internal AssemblyName RequireFile(string file)
    {
        if (!_names.TryGetValue(Path.GetFullPath(file), out var name))
            throw new FileLoadException($"Assembly not in plan: '{file}'");
        return _private[name].Name;
    }

    // 显式装载可能直接命中运行时缓存，绕过 Loader.Load。返回前按计划核对实际来源和编译产物。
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
