using System.Reflection;

namespace Aix.Alc;

// 只读程序集的类型声明，不执行代码。扫描成功后由返回的快照负责释放元数据上下文。
public static class TypeScanner
{
    // 省略 files 时扫描整份名册，传入空集合则不扫描任何文件。
    // 默认遇错即停；传入 problems 时跳过读不出的文件，由调用方汇总报告。
    public static TypeSnapshot Scan(IEnumerable<string>? files = null, List<string>? problems = null)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var registered = Metadata.Metas();
        var targets = files is null
            ? registered.Values.Select(m => m.Dll).ToArray()
            : files.Select(Path.GetFullPath).Distinct(comparer).ToArray();
        var resolver = new AssemblyResolver(registered, targets, comparer);
        var context = new MetadataLoadContext(resolver);
        try
        {
            var types = new List<Type>();
            foreach (var file in targets)
                types.AddRange(ReadTypes(context, resolver, file, problems));
            return new TypeSnapshot(context, types.ToArray());
        }
        catch
        {
            context.Dispose();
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
    private sealed class AssemblyResolver : MetadataAssemblyResolver
    {
        private readonly IReadOnlyDictionary<string, Metadata> _byName;
        private readonly Dictionary<string, Metadata> _byFile;
        private readonly PathAssemblyResolver _fallback;

        internal AssemblyResolver(IReadOnlyDictionary<string, Metadata> registered, string[] files,
            StringComparer comparer)
        {
            _byName = registered;
            _byFile = registered.Values.ToDictionary(m => m.Dll, comparer);
            var paths = Defaults.FrameworkAssemblies().Concat(files).Where(file => !_byFile.ContainsKey(file));
            _fallback = new PathAssemblyResolver(paths.Distinct(comparer));
        }

        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            return _byName.TryGetValue(assemblyName.Name!, out var meta)
                ? Load(context, meta.Dll)
                : _fallback.Resolve(context, assemblyName);
        }

        internal Assembly Load(MetadataLoadContext context, string file)
        {
            var assembly = context.LoadFromAssemblyPath(file);
            // 按原路径核对，因为文件被替换后程序集名本身也可能已经变了。
            if (_byFile.TryGetValue(file, out var meta) &&
                (assembly.ManifestModule.ModuleVersionId != meta.Guid ||
                 !string.Equals(assembly.GetName().Name, meta.Name.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception($"Assembly file changed since scan: {file}");
            return assembly;
        }
    }
}
