using System.Reflection;

namespace Aix.Alc;

public sealed partial class TypeInspector
{
    // 在本次查询中按名称或映像解析程序集，记录对应的原始文件路径。
    private sealed class Resolver : MetadataAssemblyResolver, IDisposable
    {
        // 启动器清单还包含应用依赖。不能从磁盘补回当前集合已经移除的业务程序集。
        private static readonly Lazy<PathAssemblyResolver> Framework = new(() => new PathAssemblyResolver(
            Defaults.FrameworkAssemblies().Where(path => AssemblyPlan.IsDefault(Path.GetFileNameWithoutExtension(path)))
                .Distinct(Assemblies.PathsComparer)));

        // 本次检查用到的默认程序集转发表。集合中的同名映像始终优先，不从磁盘重读。
        private Dictionary<string, IReadOnlyDictionary<(string, string), string>?>? _frameworkForwarders;
        private Assemblies? _assemblies;
        private readonly Dictionary<AssemblyImage, Assembly> _loaded = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Assembly, string> _paths = new(ReferenceEqualityComparer.Instance);

        internal Resolver(Assemblies assemblies)
        {
            _assemblies = assemblies;
        }

        // 优先使用指定集合的映像，只有运行时和装载器的基础依赖才允许从默认路径解析。
        public override Assembly? Resolve(MetadataLoadContext context, AssemblyName assemblyName)
        {
            var assemblies = _assemblies ?? throw new ObjectDisposedException(nameof(TypeInspector));
            if (assemblyName.Name is { } name && assemblies.Get(name) is { } image)
                return Load(context, image);

            var assembly = Framework.Value.Resolve(context, assemblyName);
            if (assembly is null) return null;
            lock (_loaded)
            {
                ObjectDisposedException.ThrowIf(_assemblies is null, this);
                _paths.TryAdd(assembly, assembly.Location);
            }
            return assembly;
        }

        // 使直接读取和依赖解析共用同一份元数据程序集，避免同一类型出现不同身份。
        internal Assembly Load(MetadataLoadContext context, AssemblyImage image)
        {
            lock (_loaded)
            {
                ObjectDisposedException.ThrowIf(_assemblies is null, this);
                if (_loaded.TryGetValue(image, out var assembly)) return assembly;
                CheckForwarders(image, _assemblies);
                // 元数据上下文接管流，后续解析类型时仍需读取。
                assembly = context.LoadFromStream(image.OpenStream());
                _paths.TryAdd(assembly, image.Dll);
                _loaded.Add(image, assembly);
                return assembly;
            }
        }

        // 拒绝同一类型的循环转发，避免 .NET 10 元数据解析递归耗尽调用栈。
        // 说明：只跟踪同一顶层类型。两个程序集可以把不同类型转发给对方。
        private void CheckForwarders(AssemblyImage image, Assemblies assemblies)
        {
            if (image.Forwarders is not { } forwarders) return;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (type, destination) in forwarders)
            {
                visited.Clear();
                visited.Add(image.Identity.Name);
                var next = destination;
                while (true)
                {
                    if (!visited.Add(next))
                        throw new BadImageFormatException($"Circular type forwarder: {type.Name} in {image.Dll}");
                    var targets = assemblies.Get(next) is { } found ? found.Forwarders : FrameworkForwarders(next);
                    if (targets is null || !targets.TryGetValue(type, out next)) break;
                }
            }
        }

        // 查找集合之外的默认程序集转发表。例如 System 可能将类型转回集合中的同名兼容库。
        private IReadOnlyDictionary<(string, string), string>? FrameworkForwarders(string name)
        {
            if (!AssemblyPlan.IsDefault(name) || Defaults.FrameworkFile(name) is not { } file) return null;
            _frameworkForwarders ??= new(StringComparer.OrdinalIgnoreCase);
            if (!_frameworkForwarders.TryGetValue(name, out var table))
                _frameworkForwarders.Add(name, table = AssemblyImage.ReadForwarders(file));
            return table;
        }

        // 查找本次查询实际解析过的程序集。其他检查器中的同名程序集不匹配。
        internal string? SourceFile(Assembly assembly)
        {
            lock (_loaded)
            {
                ObjectDisposedException.ThrowIf(_assemblies is null, this);
                return _paths.GetValueOrDefault(assembly);
            }
        }

        // 即使外部还持有某个 Type，也不能让解析器留住其他程序集的内容。
        public void Dispose()
        {
            lock (_loaded)
            {
                _assemblies = null;
                _frameworkForwarders = null;
                _loaded.Clear();
                _paths.Clear();
            }
        }
    }
}
