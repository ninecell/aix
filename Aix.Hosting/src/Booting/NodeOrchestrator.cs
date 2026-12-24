using Aix.Alc;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

// 节点只保留服务描述和编排器位置，不保留扫描时的类型。
internal sealed record NodeOrchestrator(
    IDictionary<string, ServiceDescriptor> Services,
    string AssemblyName,
    string ClassName,
    NodeAssemblies Assemblies)
{
    internal static NodeOrchestrator Scan(string basedir)
    {
        var registry = AssemblyRegistry.Current;
        var commands = Cmd.Commands.Current;
        var files = AssemblyFiles(basedir, registry);
        using var types = TypeScanner.ScanSnapshot(registry, [BuiltinAssemblyFile(registry), .. files]);
        var services = ServiceDiscovery.Discover(types);
        var entry = OrchestratorFinder.Find(types, files);
        return new NodeOrchestrator(services, entry.Assembly.GetName().Name!, entry.FullName!, new NodeAssemblies(registry, commands, files));
    }

    // 清单里的路径由 Manifest.Load 统一为绝对路径。其他节点的文件只参与依赖解析。
    private static HashSet<string> AssemblyFiles(string basedir, AssemblyRegistry registry)
    {
        var file = Path.Combine(basedir, Node.Manifest());
        LoggerFactory.Create<NodeOrchestrator>().Info($"reading manifest for {Node.Name()} from {file}");
        var manifest = Manifest.Load(file);
        if (!manifest.Apps.TryGetValue(Node.Type(), out var apps))
            throw new Exception($"no assemblies found for node {Node.Name()} in manifest {file}");

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = manifest.Libs.Values.SelectMany(group => group).Concat(apps).ToHashSet(comparer);
        // 能从磁盘读取声明不代表运行时能按名装载。未登记的文件不能进入节点的服务表。
        foreach (var path in files.Where(path => registry.GetByFile(path) is null))
            throw new Exception($"Assembly not registered: {path}");
        return files;
    }

    private static string BuiltinAssemblyFile(AssemblyRegistry registry)
    {
        var hosting = typeof(NodeOrchestrator).Assembly;
        var meta = registry.Get(hosting.GetName().Name!);
        if (meta is null || meta.Guid != hosting.ManifestModule.ModuleVersionId)
            throw new FileLoadException("Hosting assembly does not match the registry");
        return meta.Dll;
    }
}
