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
        var resolver = new AssemblyResolver(assemblies, null);
        var sources = assemblies.Select(image => new TypeSnapshot.Source(image)).ToArray();
        return new TypeSnapshot(new MetadataLoadContext(resolver), resolver, sources);
    }

    // 在同一个元数据上下文中读取所有目标文件的类型和来源。
    private static TypeSnapshot ScanCore(Assemblies assemblies, IEnumerable<string>? files,
        List<string>? problems, bool allowUnregistered)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var comparer = Assemblies.PathsComparer;
        var targets = files is null
            ? assemblies.Select(image => image.Dll).ToArray()
            : files.Select(Path.GetFullPath).Distinct(comparer).ToArray();
        var resolver = new AssemblyResolver(assemblies, allowUnregistered ? targets : null);
        var context = new MetadataLoadContext(resolver);
        try
        {
            var sources = new List<TypeSnapshot.Source>(targets.Length);
            foreach (var file in targets)
            {
                var image = assemblies.GetByFile(file);
                var types = resolver.ReadTypes(context, image, file, problems);
                if (types is { Length: > 0 }) sources.Add(new TypeSnapshot.Source(image, types));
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

    // 为类型扫描查找和读取依赖程序集。
    internal sealed class AssemblyResolver : MetadataAssemblyResolver, IDisposable
    {
        // 本次扫描使用的程序集集合。
        private Assemblies? _assemblies;
        // 获取本次扫描的程序集集合。扫描结果已释放时抛出异常。
        private Assemblies Snapshot => _assemblies ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        // 是否允许直接读取集合以外的指定文件。
        private readonly bool _allowUnregistered;
        // 在各次查询间复用默认运行时与装载器的路径索引，不缓存任何上下文中的程序集或类型。
        private static readonly Lazy<PathAssemblyResolver> Framework = new(() => new PathAssemblyResolver(
            Defaults.FrameworkAssemblies().Where(path => AssemblyPlan.IsDefault(Path.GetFileNameWithoutExtension(path)))
                .Distinct(Assemblies.PathsComparer)));
        // 独立文件扫描还可使用本次指定的文件，路径索引不能与其他扫描共用。
        private readonly PathAssemblyResolver _fallback;
        // 缓存已读取的程序集，避免按名称和路径分别读取同一份内容。
        private readonly Dictionary<AssemblyImage, Assembly> _loaded = new(ReferenceEqualityComparer.Instance);
        // 记录每个程序集对应的原始文件路径。
        internal ConcurrentDictionary<Assembly, string> Sources { get; } = new(ReferenceEqualityComparer.Instance);

        // 根据扫描范围确定可以从磁盘读取哪些依赖。
        internal AssemblyResolver(Assemblies assemblies, string[]? files)
        {
            _assemblies = assemblies;
            _allowUnregistered = files is not null;
            // 启动器清单也包含应用依赖，扫描指定版本时不能从清单里找回已移除的业务文件。
            _fallback = files is null ? Framework.Value
                : new PathAssemblyResolver(Defaults.FrameworkAssemblies().Concat(files).Distinct(Assemblies.PathsComparer));
        }

        // 按程序集名解析依赖，优先使用当前集合中的文件内容。
        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && Snapshot.Get(name) is { } image)
                return Load(context, image);

            var assembly = _fallback.Resolve(context, assemblyName);
            if (assembly is null) return null;
            lock (_loaded)
            {
                ObjectDisposedException.ThrowIf(_assemblies is null, this);
                Sources.TryAdd(assembly, assembly.Location);
            }
            return assembly;
        }

        // 读取目标文件声明的类型。按集合扫描时只认已登记的内容，不回读磁盘上的新版本。
        // 说明：提供 problems 时记录读取错误并返回 null，避免将失败误认为文件不含类型。
        internal Type[]? ReadTypes(MetadataLoadContext context, AssemblyImage? image, string path, List<string>? problems)
        {
            try
            {
                if (image is not null) return Load(context, image).GetTypes();
                if (!_allowUnregistered) throw new FileLoadException($"Assembly not registered: {path}");
                var assembly = context.LoadFromAssemblyPath(path);
                Sources.TryAdd(assembly, path);
                return assembly.GetTypes();
            }
            catch (Exception e) when (problems is not null && e is not OutOfMemoryException and not ObjectDisposedException)
            {
                var reason = e is ReflectionTypeLoadException load
                    ? string.Join("; ", load.LoaderExceptions.OfType<Exception>().Select(x => x.Message).Distinct())
                    : (e.InnerException ?? e).Message;
                problems.Add($"cannot load types of '{path}': {reason}");
                return null;
            }
        }

        // 解除对程序集集合和扫描缓存的引用。
        // 说明：即使外部还保存着某个 Type，也不应因此留住其他程序集的文件内容。
        public void Dispose()
        {
            lock (_loaded)
            {
                _assemblies = null;
                _loaded.Clear();
                Sources.Clear();
            }
        }

        // 从指定的文件内容读取程序集，已读过时返回原实例。
        private Assembly Load(MetadataLoadContext context, AssemblyImage image)
        {
            // 按路径直接加载不一定会填充按名称解析的缓存，两种方式需要共用同一份结果。
            lock (_loaded)
            {
                ObjectDisposedException.ThrowIf(_assemblies is null, this);
                if (_loaded.TryGetValue(image, out var assembly)) return assembly;
                // 元数据上下文会接管流，后面解析类型时还要读取，不能在这里关闭。
                assembly = context.LoadFromStream(image.OpenStream());
                Sources.TryAdd(assembly, image.Dll);
                _loaded.Add(image, assembly);
                return assembly;
            }
        }
    }
}
