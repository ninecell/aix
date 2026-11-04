using System.Reflection;
using Aix.Core;
using Aix.Hosting.Configs;
using Aix.Hosting.Loading;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Booting;

// start server
// 启动流程: 配置 → manifest 装载业务程序集 → 扫 [Service] 登记 → 找编排器拿清单 → 闭包拓扑排序 → 逐个起服务 → 挂住等停止信号
//
// :: BOOTER
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// AppLoader: 根据 manifest 加载程序集(互相依赖的一组共一个 ALC)
// AppLoadContext: 组内程序集的路由
// OrchestratorFinder: 在业务程序集里找编排器(IOrchestrator,有且只有一个)
internal sealed class Booter
{
    private const string LoggerName = "aix.Booter";

    internal Booter(string basedir, string node)
    {
        Basedir = basedir;
        Node = node;
        Config = Configure.Get<NodeSection>(NodeSection.ConfigName);

        Config.Validate();
        Log = CreateLogger();
    }

    private ILogger Log { get; }

    private string Basedir { get; }
    private string Node { get; }

    private NodeSection Config { get; }

    private static ILogger CreateLogger()
    {
        Configure.TryGet<RootOptions>(Logger.ConfigName, out var options);
        Logger.Config(options ?? RootOptions.Default);
        return Logger.Create(LoggerName);
    }

    // 加载业务程序集
    // 不会加载 aix 框架及更底层框架的程序集: 它们在 Default ALC 里
    // (.NET 运行时第一次用到时自动装进去, 并不是 aix start 时一次全部装好)
    // Default ALC 卸载不了, 所以 aix 及底层框架程序集，是无法热更的
    // 但这里加载的程序集，是我们自定义的 ALC，所以是可以热更的
    private List<Assembly> LoadAssemblies()
    {
        var file = Path.Combine(Basedir, Config.Manifest);
        Log.Info($"loading assemblies for {Config.Name} from {file}");
        var manifests = Manifest.Load(file);
        var nodeType = Config.Type;
        manifests.TryGetValue(nodeType, out var manifest);
        if (manifest == null)
            throw new Exception($"no assembly found for {nodeType} in {Config.Manifest}");
        AppLoader.Load(manifest);
        return AppLoader.Assemblies();
    }

    // 节点的一辈子:装载 → 编排 → 起服务 → 挂住等停止信号 → 收尾退出
    internal async Task<int> Run()
    {
        // 闸一开始就挂上:boot 期间来停止信号,等起完立刻收尾
        using var gate = new StopGate();

        var assemblies = LoadAssemblies();
        var ordered = StartupPlan(assemblies);

        foreach (var entry in ordered)
        {
            // TODO Init 握手:现在只 spawn+登记,服务的 Init 还没人调(Runtime 分发落地后补)
            await Services.New(entry.Kind, entry.Args);
            Log.Info($"service up: {entry.Kind}");
        }

        Log.Info($"{Config.Name}({Config.Type}) up, mode {Config.Mode}: {ordered.Count} services");

        // 挂住,等三源停止信号(Ctrl+C/SIGTERM/StopGate.Stop),收到按 0 退
        await gate.Stopped;
        Log.Info($"stopped by {gate.Reason}");
        return 0;
    }

    // 起服务前的三步:扫 [Service] 登记 → 找编排器拿两桶清单 → 合并展开闭包、拓扑排序
    private static List<ServiceEntry> StartupPlan(List<Assembly> assemblies)
    {
        // assemblies 只包含业务程序集
        // 所以还得把 aix 框架的程序集一起交给 Discover 扫描登记(只是扫描登记, 不是加载: 它早就在内存里了)
        // 后续如果还有 aix 组件，里面也有 service 需要扫描的话
        // 还得再想办法
        List<Assembly> composed = [.. assemblies, typeof(AdminConsole).Assembly];
        var metas = Services.Discover(composed);

        // 编排器在业务程序集里,有且只有一个;清单是纯数据(kind 字符串/基本类型 args),
        // 框架拿到手后不碰业务类型,不钉业务程序集
        var orchestrator = OrchestratorFinder.Find(assemblies.SelectMany(OrchestratorFinder.Types));
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception("Orchestrate() returned null");

        // 组件与服务两桶同一条路:都是 kind,合并后按 [Service(Depends)] 展开闭包、拓扑排序
        List<ServiceEntry> entries =
        [
            .. orchestration.ComponentKinds.Select(kind => new ServiceEntry(kind)),
            .. orchestration.ServiceEntries.Entries
        ];
        var registry = metas.ToDictionary(
            kv => kv.Key,
            kv => (kv.Value.Depends ?? [], kv.Value.IsSingleton()));
        return StartupOrder.Expand(entries, registry);
    }
}
