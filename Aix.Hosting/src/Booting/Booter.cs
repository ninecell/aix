using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Builtin;
using Aix.Hosting.Orchestration;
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

    // 同步读完启动数据，等待停服的任务不必保留整份程序集集合。
    internal Task<int> Run((Assemblies Assemblies, CommandCatalog Commands) startup)
    {
        // 编排期间也要接收停止信号，等服务起完再收尾。
        var gate = new StopGate();
        try
        {
            var plan = NodeOrchestrator.Scan(Basedir, startup.Assemblies, startup.Commands);
            var services = StartOrchestration(plan);
            // 编排入口、依赖和启动顺序都核对通过后，才发布服务名册和工厂。
            ServiceSystem.Start(plan.Services, plan.Assemblies.ForService);
            NodeCommandScope.Register(plan.Assemblies);
            return RunServices(gate, services);
        }
        catch
        {
            gate.Dispose();
            throw;
        }
    }

    private async Task<int> RunServices(StopGate stopGate, List<ServiceEntry> services)
    {
        using var gate = stopGate;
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
