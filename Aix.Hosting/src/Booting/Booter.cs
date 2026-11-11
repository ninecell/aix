using System.Reflection;
using Aix.Conf;
using Aix.Core;
using Aix.Core.Service;
using Aix.Hosting.Builtin;
using Aix.Hosting.Configs;
using Aix.Hosting.Loading;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Booting;

// start server
// 启动流程: 配置 → manifest 装载业务程序集 → 扫 [Service] 登记 → 找编排器拿清单 → 闭包拉起、按累计权重排启动顺序 → 逐个起服务 → 挂住等停止信号
//
// :: BOOTER
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// AppLoader: 根据 manifest 加载程序集(互相依赖的一组共一个 ALC)
// AppLoadContext: 组内程序集的路由
// OrchestratorFinder: 在业务程序集里找编排器(IOrchestrator,有且只有一个)
internal sealed class Booter
{
    internal Booter(string basedir, string nodeName)
    {
        Basedir = basedir;
        NodeName = nodeName;
        Node.Check();
        Log = Logger.Create<Booter>();
    }

    private ILogger Log { get; }

    private string Basedir { get; }
    private string NodeName { get; }


    // 装载本节点的程序集:libs(组件、第三方依赖,不热更) + apps(业务,可热更)
    // 不会加载 aix 框架及更底层框架的程序集: 它们在 Default ALC 里
    // (.NET 运行时第一次用到时自动装进去, 并不是 aix start 时一次全部装好)
    // Default ALC 卸载不了, 所以 aix 及底层框架程序集，是无法热更的
    // apps 装在自定义的可卸载 ALC 里,可以热更;libs 也装自定义 ALC,但没有换版一说
    private List<Assembly> LoadAssemblies()
    {
        var file = Path.Combine(Basedir, Node.Manifest());
        Log.Info($"loading assemblies for {NodeName} from {file}");
        var manifest = Manifest.Load(file);
        if (!manifest.Apps.TryGetValue(Node.Type(), out var apps))
            throw new Exception($"no apps found for node type '{Node.Type()}' in {Node.Manifest()}");
        AppLoader.Load([.. manifest.Libs.Values.SelectMany(v => v)], apps);
        return AppLoader.Assemblies();
    }

    // 获取需要单独启动的系统核心服务列表
    private List<Type> CoreServices()
    {
        return [typeof(AdminConsole), typeof(ServiceManager)];
    }

    private void StartOrchestration(List<Assembly> assemblies)
    {
        var orchestrator = OrchestratorFinder.Find(assemblies.SelectMany(OrchestratorFinder.Types));
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception($"no orchestration found for node {NodeName}");

        // 读取 编排模块 中额外指定的配置
        foreach (var file in orchestration.ConfigFiles)
            Configure.Load(Basedir, file);

        // 登记所有扫描到的服务
        var metas = DiscoverServices(assemblies);

        // 对 编排模块 中的服务列表及依赖关系进行排序
        List<ServiceEntry> entries = [.. orchestration.ServiceEntries.Entries];
        var orderedServices = StartupOrder.Expand(entries, metas);

        // 最终编排结果打出来:顺序/累计权重/实例数/有效依赖一目了然
        // (登记表此刻就是 Discover 的结果,Meta.Metas 取的就是它)
        Log.Info(StartupOrder.Table(orderedServices, Meta.Metas));
    }

    // 节点的一辈子:装载 → 编排 → 起服务 → 挂住等停止信号 → 收尾退出
    internal async Task<int> Run()
    {
        // 闸一开始就挂上:boot 期间来停止信号,等起完立刻收尾
        using var gate = new StopGate();

        var assemblies = LoadAssemblies();
        StartOrchestration(assemblies);

        // start admin console
        await Services.New<AdminConsole>();

        // start service manager
        var sm = await Services.New<ServiceManager>();

        // 挂住,等三源停止信号(Ctrl+C/SIGTERM/StopGate.Stop),收到按 0 退
        await gate.Stopped;
        Log.Info($"stopped by {gate.Reason}");
        return 0;
    }

    // 起服务前的三步:扫 [Service] 登记 → 找编排器拿清单 → 展开闭包、算累计权重排启动顺序
    private IReadOnlyDictionary<string, Meta> DiscoverServices(List<Assembly> assemblies)
    {
        // assemblies 是装载出来的全部程序集(libs + apps,libs 里的组件锚服务也要登记)
        // 所以还得把 aix 框架的程序集一起交给 Discover 扫描登记(只是扫描登记, 不是加载: 它早就在内存里了)
        // 后续如果还有 aix 组件，里面也有 service 需要扫描的话, 还得再想办法
        List<Assembly> composed = [.. assemblies];
        var metas = Services.Discover(composed);

        // 声明了 Conf 的服务,它的配置段必须已经在、必须绑得过:
        // 缺段 = 配置没配齐,报错并把模板打出来,别等服务起一半才炸
        foreach (var meta in metas.Values)
        {
            if (meta.Conf == null) continue;
            Configure.TryGet(meta.Conf, out var conf);
            if (conf == null)
            {
                // 输出配置模板，并报错
                var c = (Section)Activator.CreateInstance(meta.Conf)!;
                var template = c.Sample();
                throw new ConfigException(
                    $"""
                     Service config not found: {meta.Kind}.
                     Here is the config template:

                     {template}
                     """
                );
            }

            // validate if config
            var ok = (conf as Section)!.Validate(out var messages);
            if (!ok)
                throw new Exception(
                    $"""
                     Service config invalid: {meta.Kind}.
                     Messages: {string.Join("\n", messages)}
                     """
                );
        }

        return metas;
    }
}
