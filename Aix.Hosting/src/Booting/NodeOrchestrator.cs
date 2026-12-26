using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Service;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

// 记录节点的服务声明、编排器位置和程序集加载方案。
// 说明：只记录编排器的程序集名和类型全名，以便释放扫描时使用的类型。
internal sealed record NodeOrchestrator(
    IDictionary<string, ServiceDescriptor> Services,
    string AssemblyName,
    string ClassName,
    NodeAssemblies Assemblies)
{
    // 扫描节点程序集，查找服务和唯一的编排器。
    internal static NodeOrchestrator Scan(string basedir, Assemblies assemblies, CommandCatalog commands)
    {
        var files = AssemblyFiles(basedir, assemblies);
        using var types = assemblies.ScanTypes([BuiltinAssemblyFile(assemblies), .. files]);
        var services = ServiceDiscovery.Discover(types);
        var entry = OrchestratorFinder.Find(types, files);
        // 编排器来自已命名的程序集，且已确认是具体的封闭类型，两者都有名称。
        return new NodeOrchestrator(services, entry.Assembly.GetName().Name!, entry.FullName!,
            new NodeAssemblies(assemblies, commands, files));
    }

    // 从清单中选出公共库和当前节点类型的应用程序集，返回它们的绝对路径。
    // 说明：其他节点的程序集只能用于解析依赖。
    private static HashSet<string> AssemblyFiles(string basedir, Assemblies assemblies)
    {
        var file = Path.Combine(basedir, Node.Manifest());
        LoggerFactory.Create<NodeOrchestrator>().Info($"reading manifest for {Node.Name()} from {file}");
        var manifest = Manifest.Load(file);
        if (!manifest.Apps.TryGetValue(Node.Type(), out var apps))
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
