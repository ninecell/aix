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
    // 设置节点的启动名称和配置文件基准目录。
    internal Booter(string basedir, string nodeName)
    {
        Basedir = basedir;
        NodeName = nodeName;
        Logger = Logging.LoggerFactory.Create<Booter>();
    }

    private ILogger Logger { get; }

    // 解析附加配置文件路径时使用的基准目录。
    private string Basedir { get; }

    // 命令行指定的启动名称，可能与配置中的节点名称不同。
    private string NodeName { get; }

    // 启动节点并等待停服，正常退出时返回 0。
    internal async Task<int> Run()
    {
        // 编排和初始化期间也可能收到停止信号，须提前监听，等初始化完成后再处理。
        using var gate = new StopGate();
        var services = Orchestrate();
        try
        {
            return await RunServices(gate, services);
        }
        finally
        {
            NodeAssemblies.Stop();
        }
    }

    // 启动管理控制台和服务管理器，等待节点正常停止后返回 0。
    // 说明：最后关闭管理控制台，业务服务停止失败时仍可执行管理命令。
    private async Task<int> RunServices(StopGate gate, List<ServiceEntry> services)
    {
        Logger.Info("starting admin console");
        var admin = (ServiceReference)Serve.New<AdminConsole>();
        await InitService(admin, new InitRequest(), null);
        try
        {
            Logger.Info("starting service manager");
            var manager = (ServiceReference)Serve.New<ServiceManager>();
            await InitService(manager, new InitRequest { Args = [services] }, Timeout.InfiniteTimeSpan);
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
        Logger.Info("admin console stopped");
        Logger.Info("server stop finished");
        return 0;
    }

    // 请求初始化服务，失败时等待该实例退出。
    // 说明：初始化成功仅表示已安排 Start 请求，不代表 Start 已执行完毕。
    // 注意：初始化失败或被拒绝时，服务会自行退出。请求超时后仍可能初始化成功，因此要另发停止请求。
    internal static async Task InitService(ServiceReference service, InitRequest request, TimeSpan? timeout)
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
                throw new AggregateException($"Initialization and cleanup failed: {service.Identity}", failure,
                    cleanup);
            }

            throw;
        }
    }
}
