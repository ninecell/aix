using Aix.Alc;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

// 记录节点的服务声明、编排器位置和程序集加载方案。
// 说明：入口只记录程序集名和方法标识，不保留扫描时使用的反射对象。
internal sealed record NodeOrchestrator(
    IDictionary<string, ServiceDescriptor> Services,
    string AssemblyName,
    int MethodToken,
    NodeAssemblies Assemblies)
{
    // 扫描节点程序集，查找服务和唯一的编排器。
    internal static NodeOrchestrator Scan(string basedir)
    {
        var assemblies = Alc.Assemblies.Current;
        var nodeType = Node.Type();
        var files = AssemblyFiles(basedir, assemblies, nodeType);
        using var types = assemblies.ScanTypes();
        var services = ServiceDiscovery.Discover(types);
        var entry = OrchestratorFinder.Find(types, files, nodeType);
        return new NodeOrchestrator(services, entry.AssemblyName, entry.MethodToken,
            new NodeAssemblies(assemblies, files));
    }

    // 从清单中选出公共库和当前节点类型的应用程序集，返回它们的绝对路径。
    // 说明：其他节点的程序集只能用于解析依赖。
    private static HashSet<string> AssemblyFiles(string basedir, Assemblies assemblies, string nodeType)
    {
        var file = Path.Combine(basedir, Node.Manifest());
        LoggerFactory.Create<NodeOrchestrator>().Info($"reading manifest for {Node.Name()} from {file}");
        var manifest = Manifest.Load(file);
        if (!manifest.Apps.TryGetValue(nodeType, out var apps))
            throw new Exception($"no assemblies found for node {Node.Name()} in manifest {file}");

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = manifest.Libs.Values.SelectMany(group => group).Concat(apps).ToHashSet(comparer);
        // 未登记的文件即使能读出服务声明，运行时也无法按名称加载。
        foreach (var path in files.Where(path => assemblies.GetByFile(path) is null))
            throw new Exception($"Assembly not registered: {path}");
        return files;
    }

    // 检查当前 Aix.Hosting 与启动时记录的模块是否一致，并返回其文件路径。
    private static string BuiltinAssemblyFile(Assemblies assemblies)
    {
        var hosting = typeof(NodeOrchestrator).Assembly;
        // 当前运行的 Aix.Hosting 程序集有确定的名称。
        var meta = assemblies.Get(hosting.GetName().Name!);
        if (meta is null || meta.Guid != hosting.ManifestModule.ModuleVersionId)
            throw new FileLoadException("Hosting assembly does not match the startup metadata");
        return meta.Dll;
    }
}
