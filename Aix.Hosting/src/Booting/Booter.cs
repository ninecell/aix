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

// 按节点配置启动服务，并在收到停止信号后关闭节点。
internal partial class Booter
{
    // 设置节点名称和基准目录，检查启动所需的节点配置。
    internal Booter(string basedir, string nodeName)
    {
        Basedir = basedir;
        NodeName = nodeName;
        Node.Check();
        Log = Logging.LoggerFactory.Create<Booter>();
    }

    private ILogger Log { get; }

    // 解析节点配置和程序集清单相对路径时使用的基准目录。
    private string Basedir { get; }
    // 当前节点的名称。
    private string NodeName { get; }

    // 启动节点并等待停服，正常退出时返回 0。
    // 说明：启动数据在返回任务前用完，等待停服期间无需保留整份程序集集合。
    internal Task<int> Run((Assemblies Assemblies, CommandCatalog Commands) startup)
    {
        // 启动期间也可能收到停止信号，等服务启动完毕后再处理。
        var gate = new StopGate();
        try
        {
            var plan = NodeOrchestrator.Scan(Basedir, startup.Assemblies, startup.Commands);
            var services = StartOrchestration(plan);
            // 先检查编排结果，避免启动顺序有误时仍注册服务。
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

    // 启动管理控制台和服务管理器，停服时最后关闭控制台。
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

    // 初始化服务，失败时等待该实例退出。
    // 注意：初始化失败或被拒绝时，服务会自行退出。请求超时后仍可能初始化成功，因此要另发停止请求。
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
