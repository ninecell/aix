using Aix.Hosting.Builtin;
using Aix.Logging;
using Serve = Aix.Service.Service;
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
        ServiceSystem.Start(plan.Services, plan.Assemblies.ForService);
        NodeCommandScope.Register(plan.Assemblies);

        Log.Info("starting admin console");
        var admin = (ServiceReference)Serve.New<AdminConsole>();
        await Initialize(admin, new InitRequest(), null);
        try
        {
            Log.Info("starting service manager");
            var manager = (ServiceReference)Serve.New<ServiceManager>();
            await Initialize(manager, new InitRequest { Args = [services] }, Timeout.InfiniteTimeSpan);
            await StopSignal(gate, manager);
        }
        catch (Exception failure)
        {
            try
            {
                await StopAndRetire(admin, gate.Stopped.IsCompleted ? gate.Reason : "startup failed", null);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("Node failed and admin console cleanup failed", failure, cleanup);
            }
            throw;
        }

        await StopAndRetire(admin, gate.Reason, null);
        Log.Info("admin console stopped");
        Log.Info("server stop finished");
        return 0;
    }

    // Init 抛错或拒绝时运行时自发退出。请求超时则尚不知道结果，补送 Stop 以免迟到的成功留下孤儿。
    internal static async Task Initialize(ServiceReference service, InitRequest request, TimeSpan? timeout)
    {
        try
        {
            var response = await service.Request(request, timeout);
            if (response is not { Ok: true })
            {
                var reason = string.IsNullOrWhiteSpace(response?.Error) ? "" : $": {response.Error}";
                throw new InvalidOperationException($"Service initialization failed: {service.Identity}{reason}");
            }
        }
        catch (Exception failure)
        {
            try
            {
                if (failure is CallException { Code: CallException.Timeout })
                    await StopAndRetire(service, "startup timed out", timeout);
                else
                    await WaitForRetirement(service);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException($"Initialization and cleanup failed: {service.Identity}", failure, cleanup);
            }
            throw;
        }
    }
}
