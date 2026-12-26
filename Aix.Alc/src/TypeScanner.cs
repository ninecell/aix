using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Alc;

// 只读程序集的类型声明，不执行代码。扫描成功后由返回的快照负责释放元数据上下文。
internal static class TypeScanner
{
    // 独立检查文件时，显式给出的路径可以不属于任何集合。
    internal static TypeSnapshot ScanFiles(IEnumerable<string> files, List<string>? problems = null) =>
        ScanCore(new Assemblies([]), files, problems, true);

    // 指定集合后，只从该版本读取入口和依赖，不从磁盘补回已移除的文件。
    internal static TypeSnapshot Scan(Assemblies assemblies, IEnumerable<string>? files, List<string>? problems = null) =>
        ScanCore(assemblies, files, problems, false);

    private static TypeSnapshot ScanCore(Assemblies assemblies, IEnumerable<string>? files,
        List<string>? problems, bool allowUnregistered)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var targets = files is null
            ? assemblies.Select(m => m.Dll).ToArray()
            : files.Select(Path.GetFullPath).Distinct(comparer).ToArray();
        var resolver = new AssemblyResolver(assemblies, allowUnregistered ? targets : null, comparer);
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
        private Assemblies? _assemblies;
        private Assemblies Snapshot => _assemblies ?? throw new ObjectDisposedException(nameof(TypeSnapshot));
        private readonly bool _allowUnregistered;
        private readonly PathAssemblyResolver _fallback;
        private readonly Dictionary<Metadata, Assembly> _loaded = new(ReferenceEqualityComparer.Instance);
        internal ConcurrentDictionary<Assembly, string> Sources { get; } = new(ReferenceEqualityComparer.Instance);

        internal AssemblyResolver(Assemblies assemblies, string[]? files, StringComparer comparer)
        {
            _assemblies = assemblies;
            _allowUnregistered = files is not null;
            // 启动器名单还包含应用依赖。按版本扫描时，不能从名单里找回已删除的业务文件。
            var defaults = Defaults.FrameworkAssemblies();
            var paths = files is null
                ? defaults.Where(path => AssemblyPlan.IsDefault(Path.GetFileNameWithoutExtension(path)))
                : defaults.Concat(files);
            _fallback = new PathAssemblyResolver(paths.Distinct(comparer));
        }

        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && Snapshot.Get(name) is { } meta)
                return Load(context, meta);

            var assembly = _fallback.Resolve(context, assemblyName);
            if (assembly is not null) Sources.TryAdd(assembly, assembly.Location);
            return assembly;
        }

        internal Assembly Load(MetadataLoadContext context, string file)
        {
            if (Snapshot.GetByFile(file) is { } meta) return Load(context, meta);
            if (!_allowUnregistered) throw new FileLoadException($"Assembly not registered: {file}");

            var assembly = context.LoadFromAssemblyPath(file);
            Sources.TryAdd(assembly, file);
            return assembly;
        }

        // 外部可能还留着扫描出来的 Type，不能让它经由解析器保留整张登记表。
        public void Dispose()
        {
            _assemblies = null;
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
