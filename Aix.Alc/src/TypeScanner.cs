using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Alc;

// 只读程序集的类型声明，不执行代码。扫描成功后由返回的快照负责释放元数据上下文。
public static class TypeScanner
{
    // 省略 files 时扫描整份名册，传入空集合则不扫描任何文件。
    // 默认遇错即停；传入 problems 时跳过读不出的文件，由调用方汇总报告。
    public static TypeSnapshot Scan(IEnumerable<string>? files = null, List<string>? problems = null)
    {
        return ScanFiles(AssemblyRegistry.Current, files, problems, true);
    }

    // 固定这次扫描用的名册，之后查询基类和注解时也从同一份名册解析依赖。
    public static TypeSnapshot ScanSnapshot(AssemblyRegistry registry, IEnumerable<string>? files = null,
        List<string>? problems = null)
    {
        return ScanFiles(registry, files, problems, false);
    }

    private static TypeSnapshot ScanFiles(AssemblyRegistry registry, IEnumerable<string>? files,
        List<string>? problems, bool allowUnregistered)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var targets = files is null
            ? registry.Entries.Values.Select(m => m.Dll).ToArray()
            : files.Select(Path.GetFullPath).Distinct(comparer).ToArray();
        var resolver = new AssemblyResolver(registry, allowUnregistered ? targets : null, comparer);
        var context = new MetadataLoadContext(resolver);
        try
        {
            var types = new List<Type>();
            foreach (var file in targets)
                types.AddRange(ReadTypes(context, resolver, file, problems));
            return new TypeSnapshot(context, types.ToArray(), resolver);
        }
        catch
        {
            context.Dispose();
            resolver.Dispose();
            throw;
        }
    }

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

    // 已登记的依赖按程序集内部名称查找，文件名不一定与它相同。
    internal sealed class AssemblyResolver : MetadataAssemblyResolver, IDisposable
    {
        private AssemblyRegistry? _registry;
        private AssemblyRegistry Registry => _registry ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        private readonly bool _allowUnregistered;
        private readonly PathAssemblyResolver _fallback;
        private readonly Dictionary<Metadata, Assembly> _loaded = new(ReferenceEqualityComparer.Instance);
        internal ConcurrentDictionary<Assembly, string> Sources { get; } = new(ReferenceEqualityComparer.Instance);

        internal AssemblyResolver(AssemblyRegistry registry, string[]? files, StringComparer comparer)
        {
            _registry = registry;
            _allowUnregistered = files is not null;
            var paths = Defaults.FrameworkAssemblies().Concat(files ?? []).Where(file => registry.GetByFile(file) is null);
            _fallback = new PathAssemblyResolver(paths.Distinct(comparer));
        }

        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && Registry.Get(name) is { } meta)
                return Load(context, meta);

            var assembly = _fallback.Resolve(context, assemblyName);
            if (assembly is not null) Sources.TryAdd(assembly, assembly.Location);
            return assembly;
        }

        internal Assembly Load(MetadataLoadContext context, string file)
        {
            if (Registry.GetByFile(file) is { } meta) return Load(context, meta);
            if (!_allowUnregistered) throw new FileLoadException($"Assembly not registered: {file}");

            var assembly = context.LoadFromAssemblyPath(file);
            Sources.TryAdd(assembly, file);
            return assembly;
        }

        // 外部可能还留着扫描出来的 Type，不能让它经由解析器保留整张登记表。
        public void Dispose()
        {
            _registry = null;
            _loaded.Clear();
            Sources.Clear();
        }

        private Assembly Load(MetadataLoadContext context, Metadata meta)
        {
            // 直接加载不会建立按名称解析的缓存，两条路径要共用同一次读取。
            lock (_loaded)
            {
                if (_loaded.TryGetValue(meta, out var assembly)) return assembly;
                // 上下文接管流，直到释放前都可能再读，不能在这里用 using。
                assembly = context.LoadFromStream(meta.OpenStream());
                Sources.TryAdd(assembly, meta.Dll);
                _loaded.Add(meta, assembly);
                return assembly;
            }
        }
    }
}
