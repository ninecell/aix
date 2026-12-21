using Aix.Core;
using Aix.Hosting.Builtin;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Aix.Service;
using Aix.Service.Messaging;
using Aix.Service.Runtime;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Booting;

// start server
// 先按节点清单读取服务声明，再运行编排器，补全依赖并按累计权重启动服务。
internal partial class Booter
{
    internal Booter(string basedir, string nodeName)
    {
        Basedir = basedir;
        NodeName = nodeName;
        Node.Check();
        Log = Logging.LoggerFactory.Create<Booter>();
    }

    private ILogger Log { get; }

    private string Basedir { get; }
    private string NodeName { get; }


    // 节点的一辈子:发现服务 → 编排 → 起服务 → 挂住等停止信号 → 收尾退出
    internal async Task<int> Run()
    {
        // 闸一开始就挂上:boot 期间来停止信号,等起完立刻收尾~
        using var gate = new StopGate();

        var plan = NodeOrchestrator.Scan(Basedir);
        var services = StartOrchestration(plan);
        // 编排入口、依赖和启动顺序都核对通过后，才发布服务名册和工厂。
        ServiceSystem.Start(plan.Services);

        var admin = await StartAdminConsole();
        try
        {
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

    private async Task<IServiceReference> StartAdminConsole()
    {
        Log.Info("starting admin console");
        var admin = Services.New<AdminConsole>();
        await admin.Init();
        return admin;
    }


    private Task<InitResponse> StartServiceManager(List<ServiceEntry> services)
    {
        Log.Info("starting service manager");
        var sm = Services.New<ServiceManager>();
        return sm.Init(services);
    }
}
