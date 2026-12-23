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
        var files = AssemblyFiles(basedir);
        using var types = TypeScanner.Scan([BuiltinAssemblyFile(), .. files]);
        var services = ServiceDiscovery.Discover(types);
        var entry = OrchestratorFinder.Find(types, files);
        return new NodeOrchestrator(services, entry.Assembly.GetName().Name!, entry.FullName!, new NodeAssemblies(files));
    }

    // 清单里的路径由 Manifest.Load 统一为绝对路径。其他节点的文件只参与依赖解析。
    private static HashSet<string> AssemblyFiles(string basedir)
    {
        var file = Path.Combine(basedir, Node.Manifest());
        LoggerFactory.Create<NodeOrchestrator>().Info($"reading manifest for {Node.Name()} from {file}");
        var manifest = Manifest.Load(file);
        if (!manifest.Apps.TryGetValue(Node.Type(), out var apps))
            throw new Exception($"no assemblies found for node {Node.Name()} in manifest {file}");

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = manifest.Libs.Values.SelectMany(group => group).Concat(apps).ToHashSet(comparer);
        // 能从磁盘读取声明不代表运行时能按名装载。未登记的文件不能进入节点的服务表。
        var registered = Metadata.Metas().Values.Select(m => m.Dll).ToHashSet(comparer);
        foreach (var path in files.Where(path => !registered.Contains(path)))
            throw new Exception($"Assembly not registered: {path}");
        return files;
    }

    private static string BuiltinAssemblyFile()
    {
        // 从流装载时 Location 为空，优先取扫描名册中的原文件。
        var hosting = typeof(NodeOrchestrator).Assembly;
        var file = Metadata.Get(hosting.GetName().Name!)?.Dll ?? hosting.Location;
        return file.Length > 0 ? file : throw new Exception("Hosting assembly file not found");
    }
}
