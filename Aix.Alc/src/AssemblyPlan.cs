using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 固定一次装载可用的内容。同一份计划可以创建多个环境，私有程序集只共享原始字节。
public sealed class AssemblyPlan
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    private static readonly Lazy<HashSet<string>> Infrastructure = new(FindInfrastructure);

    private readonly Dictionary<string, Image> _images = new(NoCase);
    private readonly Dictionary<string, string> _names = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, SharedSource> _shared = new(NoCase);
    private sealed record SharedSource(AssemblyName Name, long Id, Guid Mvid);

    private AssemblyPlan(IEnumerable<Assembly> shared)
    {
        foreach (var assembly in shared)
        {
            var name = assembly.GetName().Name!;
            var source = AssemblyLoadContext.GetLoadContext(assembly);
            if (source != AssemblyLoadContext.Default && source is not AssemblyContext.Loader { Owner.Kind: ContextKind.Shared })
                throw new FileLoadException($"Cannot share a private assembly: {name}");
            if (IsDefault(name) && source != AssemblyLoadContext.Default)
                throw new FileLoadException($"Reserved assembly: {name}");
            var id = source is AssemblyContext.Loader loader ? loader.Owner.Id : ContextRegistry.DefaultId;
            var binding = new SharedSource(assembly.GetName(), id, assembly.ManifestModule.ModuleVersionId);
            if (!_shared.TryAdd(name, binding) && _shared[name].Id != id)
                throw new FileLoadException($"Conflicting shared assembly: {name}");
        }
    }

    // 独立输入不修改部署名册，适合准备同名的新版本。所有私有依赖都要显式给出。
    public static AssemblyPlan FromFiles(IEnumerable<string> files, params Assembly[] shared)
    {
        var plan = new AssemblyPlan(shared);
        foreach (var file in files) plan.Add(Path.GetFullPath(file), null);
        plan.Validate();
        return plan;
    }

    // 从已登记的入口沿引用表收集下行依赖。到达共享边界即停止，不把宿主的依赖再装一份。
    public static AssemblyPlan FromRoot(string rootFile, params Assembly[] shared)
        => FromRoots([rootFile], shared);

    public static AssemblyPlan FromRoots(IEnumerable<string> files, params Assembly[] shared)
    {
        var plan = new AssemblyPlan(shared);
        var registered = Metadata.Metas();
        var queue = new Queue<Metadata>();
        foreach (var file in files)
        {
            var root = Metadata.GetByFile(Path.GetFullPath(file))
                       ?? throw new FileLoadException($"assembly metadata not loaded: '{file}'");
            // 部署清单可以列出已经共享的文件，但不能借此把另一版装成私有副本。
            if (plan._shared.TryGetValue(root.Name.Name!, out var source))
            {
                CheckIdentity(root.Name, source.Name);
                if (root.Guid != source.Mvid || Metadata.Read(root.Dll, false) != root)
                    throw new FileLoadException($"Shared assembly file changed: {root.Dll}");
                continue;
            }
            if (IsDefault(root.Name.Name!))
            {
                var supplied = Defaults.TryLoad(root.Dll);
                if (supplied is null || supplied.ManifestModule.ModuleVersionId != root.Guid)
                    throw new FileLoadException($"Default assembly mismatch: {root.Dll}");
                continue;
            }
            queue.Enqueue(root);
        }
        while (queue.TryDequeue(out var meta))
        {
            if (plan._images.ContainsKey(meta.Name.Name!)) continue;
            var image = plan.Add(meta.Dll, meta);
            foreach (var reference in image.Metadata.Refs)
            {
                var name = reference.Name!;
                if (plan._shared.ContainsKey(name) || IsDefault(name)) continue;
                if (!registered.TryGetValue(name, out var dependency))
                    throw new FileLoadException($"Missing dependency '{name}' of '{meta.Name.Name}'");
                queue.Enqueue(dependency);
            }
        }
        plan.Validate();
        return plan;
    }

    public bool IsPrivate(string name) => _images.ContainsKey(name);

    // 从已核对的内容选取入口及其下行依赖，不再读取磁盘，也不复制程序集字节。
    public AssemblyPlan ForEntry(string name)
    {
        if (!_images.ContainsKey(name)) throw new FileLoadException($"Unknown entry assembly: {name}");
        var result = new AssemblyPlan([]);
        var pending = new Queue<string>([name]);
        while (pending.TryDequeue(out var key))
        {
            if (_shared.TryGetValue(key, out var source))
            {
                result._shared.TryAdd(key, source);
                continue;
            }
            if (!_images.TryGetValue(key, out var image) || !result._images.TryAdd(key, image)) continue;
            result._names.Add(image.Metadata.Dll, key);
            foreach (var dependency in image.Metadata.Refs) pending.Enqueue(dependency.Name!);
        }
        return result;
    }

    // 注册表只有一份，沿它实际引用的引导依赖确定来源；不能从命令行程序反推整份应用都要共享。
    private static HashSet<string> FindInfrastructure()
    {
        var root = typeof(ContextRegistry).Assembly;
        var names = new HashSet<string>(NoCase) { root.GetName().Name! };
        var pending = new Queue<AssemblyName>(root.GetReferencedAssemblies());
        while (pending.TryDequeue(out var reference))
        {
            var name = reference.Name!;
            if (RuntimeAssets.Contains(name) || !names.Add(name)) continue;
            var file = Defaults.FrameworkFile(name) ?? throw new FileLoadException($"Missing loader dependency: {name}");
            var metadata = Metadata.Read(file, false);
            CheckIdentity(reference, metadata.Name);
            foreach (var child in metadata.Refs) pending.Enqueue(child);
        }
        return names;
    }

    internal static bool IsDefault(string name) => RuntimeAssets.Contains(name) || Infrastructure.Value.Contains(name);

    private Image Add(string file, Metadata? expected)
    {
        if (_names.TryGetValue(file, out var existing)) return _images[existing];
        var bytes = File.ReadAllBytes(file);
        using var stream = new MemoryStream(bytes, writable: false);
        var meta = Metadata.ReadFromStream(file, stream, false);
        if (expected is not null && meta != expected)
            throw new FileLoadException($"assembly file changed since scan: '{file}'");
        var name = meta.Name.Name!;
        if (IsDefault(name) || _shared.ContainsKey(name))
            throw new FileLoadException($"Assembly cannot be private: {name}");
        var image = new Image(meta, bytes);
        if (!_images.TryAdd(name, image)) throw new FileLoadException($"Duplicate private assembly: {name}");
        _names.Add(file, name);
        return image;
    }

    private void Validate()
    {
        foreach (var image in _images.Values)
        foreach (var reference in image.Metadata.Refs)
        {
            var name = reference.Name!;
            var actual = _images.GetValueOrDefault(name)?.Metadata.Name ?? _shared.GetValueOrDefault(name)?.Name;
            if (actual is null && IsDefault(name) && Defaults.FrameworkFile(name) is { } file)
                actual = AssemblyName.GetAssemblyName(file);
            if (actual is null)
                throw new FileLoadException($"Missing dependency '{name}' of '{image.Metadata.Name.Name}'");
            CheckIdentity(reference, actual);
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

    internal AssemblyName RequireFile(string file)
    {
        if (!_names.TryGetValue(Path.GetFullPath(file), out var name))
            throw new FileLoadException($"Assembly not in plan: '{file}'");
        return _images[name].Metadata.Name;
    }

    // 显式装载可能直接命中运行时缓存，绕过 Loader.Load。返回前按计划核对实际来源和编译产物。
    internal Assembly LoadExplicit(AssemblyLoadContext context, AssemblyName request)
    {
        var assembly = context.LoadFromAssemblyName(request);
        CheckIdentity(request, assembly.GetName());
        var name = request.Name!;
        var source = AssemblyLoadContext.GetLoadContext(assembly);
        if (_images.TryGetValue(name, out var image))
        {
            if (source == context && assembly.ManifestModule.ModuleVersionId == image.Metadata.Guid) return assembly;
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
        if (_images.TryGetValue(name, out var image))
        {
            CheckIdentity(request, image.Metadata.Name);
            using var stream = new MemoryStream(image.Bytes, writable: false);
            return context.LoadFromStream(stream);
        }
        if (_shared.TryGetValue(name, out var shared))
        {
            CheckIdentity(request, shared.Name);
            if (shared.Id == ContextRegistry.DefaultId) return AssemblyLoadContext.Default.LoadFromAssemblyName(shared.Name);
            return sources[shared.Id].Get(name) ?? throw new FileLoadException($"Shared assembly unavailable: {name}");
        }
        if (IsDefault(name)) return AssemblyLoadContext.Default.LoadFromAssemblyName(request);
        throw new FileLoadException($"Assembly not declared: {request}");
    }

    private sealed record Image(Metadata Metadata, byte[] Bytes);
}
