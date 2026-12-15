using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Admin;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Builtin;

[Service("Aix.AdminConsole", Conf = typeof(NodeSection))]
public class AdminConsole : ServiceBase
{
    private SocketServer _server = null!;

    protected override Task<InitResponse> Init(InitRequest request)
    {
        GetConfig(out NodeSection? config);
        if (config == null) throw new Exception("config not found, section: [node]");

        _server = new SocketServer(config.AdminPort);
        _server.Start();
        return Task.FromResult(new InitResponse(true));
    }

    protected override Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 本服务不热更
        return Task.FromResult(new ReloadResponse(true));
    }

    // admin console stop 指令在 booter 里面手工触发
    // 在所有服务 stop 都执行完之后
    // 才会执行 admin console 的 stop，来关闭管理端口
    protected override async Task<StopResponse> Stop(StopRequest request)
    {
        return new StopResponse(true);
    }
}
