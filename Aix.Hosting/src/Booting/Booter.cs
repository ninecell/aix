using System.Reflection;
using Aix.Conf;
using Aix.Core;
using Aix.Core.Messaging;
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
// AppLoader: 根据 manifest 加载程序集(每个 dll 一个可卸载 ALC, 依赖走名册快照)
// Registry: 进程级名册(name -> 现役程序集), 热更换版单位是上行闭包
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
            throw new Exception($"no apps found for node type '{Node.Type()}' in [apps] section, file: {file}");

        AppLoader.Load([.. manifest.Libs.Values.SelectMany(v => v)], apps);
        return AppLoader.Assemblies();
    }

    // 进行服务前置检查
    private void PrecheckService(Meta meta)
    {
        if (meta.Conf == null) return;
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

    // 获取需要单独启动的系统核心服务列表
    private Task<InitResponse> StartAdminConsole()
    {
        Log.Info("starting admin console");
        var meta = Meta.Resolve<AdminConsole>(true);
        PrecheckService(meta);
        var ac = Services.New<AdminConsole>();
        return ac.Init();
    }


    private Task<InitResponse> StartServiceManager(List<ServiceEntry> services)
    {
        Log.Info("starting service manager");
        var meta = Meta.Resolve<ServiceManager>(true);
        PrecheckService(meta);
        var sm = Services.New<ServiceManager>();
        return sm.Init(services);
    }

    // 根据节点的启动编排文件，生成待启动的服务列表（根据依赖进行权重排序）
    private List<ServiceEntry> StartOrchestration(List<Assembly> assemblies)
    {
        // find orchestration module
        var orchestrator = OrchestratorFinder.Find(assemblies.SelectMany(OrchestratorFinder.Types));
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception($"no orchestration found for node {NodeName}");

        // 读取 编排模块 中额外指定的配置
        foreach (var file in orchestration.ConfigFiles)
            Configure.Load(Basedir, file);

        // 根据 编排模块 中的 service 列表生成待启动服务列表
        // 对 编排模块 中的服务列表及依赖关系进行排序
        List<ServiceEntry> entries = [.. orchestration.ServiceEntries.Entries];
        var metas = DiscoverServices(assemblies);
        var orderedServices = StartupOrder.Expand(entries, metas);
        return orderedServices;
    }

    // 节点的一辈子:装载 → 编排 → 起服务 → 挂住等停止信号 → 收尾退出
    internal async Task<int> Run()
    {
        // 闸一开始就挂上:boot 期间来停止信号,等起完立刻收尾~
        using var gate = new StopGate();

        await StartAdminConsole();

        var assemblies = LoadAssemblies();
        var services = StartOrchestration(assemblies);

        // start service manager
        await StartServiceManager(services);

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
        // var thisAssembly = Assembly.GetExecutingAssembly();
        List<Assembly> composed = [.. assemblies /*, thisAssembly*/];
        var metas = Services.Discover(composed);
        // 缓存起来
        foreach (var meta in metas) Meta.Add(meta.Value);

        // 声明了 Conf 的服务,它的配置段必须已经在、必须绑得过:
        // 缺段 = 配置没配齐,报错并把模板打出来,别等服务起一半才炸
        foreach (var meta in metas.Values) PrecheckService(meta);

        return metas;
    }
}
