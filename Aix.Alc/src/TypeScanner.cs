using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Alc;

// 从程序集元数据中读取类型声明，生成可供查询的类型集合。
internal static class TypeScanner
{
    // 直接扫描指定文件中的类型，不要求事先创建程序集集合。
    internal static TypeSnapshot ScanFiles(IEnumerable<string> files, List<string>? problems = null) =>
        ScanCore(new Assemblies([]), files, problems, true);

    // 读取指定集合中的类型声明。files 为 null 时扫描整个集合，传空列表时不扫描。
    internal static TypeSnapshot Scan(Assemblies assemblies, IEnumerable<string>? files, List<string>? problems = null) =>
        ScanCore(assemblies, files, problems, false);

    // 打开按需查询。所有程序集均可用于解析依赖，只有候选程序集需要枚举类型。
    internal static TypeSnapshot Open(Assemblies assemblies)
    {
        var resolver = new AssemblyResolver(assemblies, null, Assemblies.PathsComparer);
        var sources = assemblies.Select(file => new TypeSnapshot.Source(file)).ToArray();
        return new TypeSnapshot(new MetadataLoadContext(resolver), resolver, sources);
    }

    // 在同一个元数据上下文中读取所有目标文件的类型和来源。
    private static TypeSnapshot ScanCore(Assemblies assemblies, IEnumerable<string>? files,
        List<string>? problems, bool allowUnregistered)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var comparer = Assemblies.PathsComparer;
        var targets = files is null
            ? assemblies.Select(m => m.Dll).ToArray()
            : files.Select(Path.GetFullPath).Distinct(comparer).ToArray();
        var resolver = new AssemblyResolver(assemblies, allowUnregistered ? targets : null, comparer);
        var context = new MetadataLoadContext(resolver);
        try
        {
            var sources = new List<TypeSnapshot.Source>(targets.Length);
            foreach (var file in targets)
            {
                var types = ReadTypes(context, resolver, file, problems);
                if (types.Length > 0) sources.Add(new TypeSnapshot.Source(assemblies.GetByFile(file), types));
            }
            return new TypeSnapshot(context, resolver, sources.ToArray());
        }
        catch
        {
            context.Dispose();
            resolver.Dispose();
            throw;
        }
    }

    // 读取一个程序集声明的类型。
    // 说明：提供 problems 时，记录读取错误并返回空数组以继续扫描；内存不足仍向外抛出。
    private static Type[] ReadTypes(MetadataLoadContext context, AssemblyResolver resolver, string file,
        List<string>? problems)
    {
        try
        {
            return resolver.Load(context, file).GetTypes();
        }
        catch (Exception e) when (problems is not null && e is not OutOfMemoryException)
        {
            var reason = e is ReflectionTypeLoadException load
                ? string.Join("; ", load.LoaderExceptions.OfType<Exception>().Select(x => x.Message).Distinct())
                : (e.InnerException ?? e).Message;
            problems.Add($"cannot load types of '{file}': {reason}");
            return [];
        }
    }

    // 为类型扫描查找和读取依赖程序集。
    internal sealed class AssemblyResolver : MetadataAssemblyResolver, IDisposable
    {
        // 本次扫描使用的程序集集合。
        private Assemblies? _assemblies;
        // 获取本次扫描的程序集集合。扫描结果已释放时抛出异常。
        private Assemblies Snapshot => _assemblies ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        // 是否允许直接读取集合以外的指定文件。
        private readonly bool _allowUnregistered;
        // 在集合中找不到依赖时，用允许读取的文件路径继续查找。
        private readonly PathAssemblyResolver _fallback;
        // 缓存已读取的程序集，避免按名称和路径分别读取同一份内容。
        private readonly Dictionary<Metadata, Assembly> _loaded = new(ReferenceEqualityComparer.Instance);
        // 记录每个程序集对应的原始文件路径。
        internal ConcurrentDictionary<Assembly, string> Sources { get; } = new(ReferenceEqualityComparer.Instance);

        // 根据扫描范围确定可以从磁盘读取哪些依赖。
        internal AssemblyResolver(Assemblies assemblies, string[]? files, StringComparer comparer)
        {
            _assemblies = assemblies;
            _allowUnregistered = files is not null;
            // 启动器清单也包含应用依赖，扫描指定版本时不能从清单里找回已移除的业务文件。
            var defaults = Defaults.FrameworkAssemblies();
            var paths = files is null
                ? defaults.Where(path => AssemblyPlan.IsDefault(Path.GetFileNameWithoutExtension(path)))
                : defaults.Concat(files);
            _fallback = new PathAssemblyResolver(paths.Distinct(comparer));
        }

        // 按程序集名解析依赖，优先使用当前集合中的文件内容。
        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && Snapshot.Get(name) is { } meta)
                return Load(context, meta);

            var assembly = _fallback.Resolve(context, assemblyName);
            if (assembly is not null) Sources.TryAdd(assembly, assembly.Location);
            return assembly;
        }

        // 按路径读取待扫描的程序集。扫描指定集合时拒绝集合外的文件。
        internal Assembly Load(MetadataLoadContext context, string file)
        {
            if (Snapshot.GetByFile(file) is { } meta) return Load(context, meta);
            if (!_allowUnregistered) throw new FileLoadException($"Assembly not registered: {file}");

            var assembly = context.LoadFromAssemblyPath(file);
            Sources.TryAdd(assembly, file);
            return assembly;
        }

        // 解除对程序集集合和扫描缓存的引用。
        // 说明：即使外部还保存着某个 Type，也不应因此留住其他程序集的文件内容。
        public void Dispose()
        {
            _assemblies = null;
            _loaded.Clear();
            Sources.Clear();
        }

        // 从指定的文件内容读取程序集，已读过时返回原实例。
        internal Assembly Load(MetadataLoadContext context, Metadata meta)
        {
            // 按路径直接加载不一定会填充按名称解析的缓存，两种方式需要共用同一份结果。
            lock (_loaded)
            {
                if (_loaded.TryGetValue(meta, out var assembly)) return assembly;
                // 元数据上下文会接管流，后面解析类型时还要读取，不能在这里关闭。
                assembly = context.LoadFromStream(meta.OpenStream());
                Sources.TryAdd(assembly, meta.Dll);
                _loaded.Add(meta, assembly);
                return assembly;
            }
        }
    }
}
