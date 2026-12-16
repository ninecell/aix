using System.Reflection;
using Aix.Alc;
using Aix.Conf;
using Aix.Core;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Hosting.Builtin;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Booting;

// start server
// 启动流程: 配置 → manifest 装载业务程序集 → 扫 [Service] 登记 → 找编排器拿清单 → 依赖补全、按累计权重排启动顺序 → 逐个起服务 → 挂住等停止信号
//
// :: BOOTER
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// Registry: 根据 manifest 加载程序集(每个 dll 一个可卸载 ALC, 依赖走名册快照)
//           进程级名册(name -> 现役程序集), 热更换版单位是上行依赖
// OrchestratorFinder: 在业务程序集里找编排器(IOrchestrator,有且只有一个)
internal partial class Booter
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


    // 节点的一辈子:装载 → 编排 → 起服务 → 挂住等停止信号 → 收尾退出
    internal async Task<int> Run()
    {
        // 闸一开始就挂上:boot 期间来停止信号,等起完立刻收尾~
        using var gate = new StopGate();

        var admin = await StartAdminConsole();
        try
        {
            var assemblies = LoadAssemblies();
            var services = StartOrchestration(assemblies);
            await StartServiceManager(services);
            await StopSignal(gate);
        }
        finally
        {
            // 后续启动失败也要停管理服务；业务停服失败时仍在 StopSignal 内等待重试。
            await StopAdminConsole(admin, gate.Stopped.IsCompleted ? gate.Reason : "startup failed");
        }
        Log.Info("server stop finished");
        return 0;
    }

    private async Task<Reference> StartAdminConsole()
    {
        Log.Info("starting admin console");
        var admin = Services.New<AdminConsole>();
        await admin.Init();
        return admin;
    }


    // 装载本节点的程序集:libs(组件、第三方依赖) + apps(业务), 都参与热更
    // 不会加载 aix 框架及更底层框架的程序集: 它们在 Default ALC 里
    // (.NET 运行时第一次用到时自动装进去, 并不是 aix start 时一次全部装好)
    // Default ALC 卸载不了, 所以 aix 及底层框架程序集，是无法热更的
    // 清单里的件每个 dll 一个可卸载 ALC, 换版单位 = 被换 dll 的上行依赖
    private IReadOnlyList<Assembly> LoadAssemblies()
    {
        var file = Path.Combine(Basedir, Node.Manifest());
        Log.Info($"loading assemblies for {NodeName} from {file}");
        var manifest = Manifest.Load(file);
        return !manifest.Apps.TryGetValue(Node.Type(), out var apps)
            ? throw new Exception($"no assemblies found for node {NodeName} in manifest {file}")
            : Assemblies.Require([.. manifest.Libs.Values.SelectMany(v => v), .. apps]);
    }

    private Task<InitResponse> StartServiceManager(List<ServiceEntry> services)
    {
        Log.Info("starting service manager");
        var sm = Services.New<ServiceManager>();
        return sm.Init(services);
    }
}
