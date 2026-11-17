using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Builtin;

// HTTP 侧整体屏蔽中: 本机 aix 进程里 HttpListener.Start 报"句柄无效"(错误 6,见 demo 日志),
// 但同机独立 PowerShell 进程三个前缀全通——病根未明,admin 命令通道等查明或换 Kestrel 再整段恢复
[Service("Aix.AdminConsole", Reloadable = false, Conf = typeof(NodeSection))]
internal sealed class AdminConsole : ServiceBase
{
    // private Task _loop = Task.CompletedTask;
    // private volatile bool _running;
    // private HttpListener socket = null!;


    protected override Task<InitResponse> Init(InitRequest request)
    {
        GetConfig(out NodeSection? config);
        // socket = new HttpListener();
        // socket.Prefixes.Add($"http://127.0.0.1:{Node.AdminPort()}/");
        // socket.Start();
        //
        // _running = true;
        // _loop = RunLoop();
        return Task.FromResult(new InitResponse(true));
    }

    // private async Task RunLoop()
    // {
    //     while (_running)
    //     {
    //         HttpListenerContext http;
    //         try
    //         {
    //             http = await socket.GetContextAsync();
    //         }
    //         catch (Exception) when (!_running)
    //         {
    //             Context.Warn("admin console stopped");
    //             break;
    //         }
    //         catch (Exception e)
    //         {
    //             Context.Error($"admin socket accept error :{e.Message}");
    //             continue;
    //         }
    //
    //         // 每请求一个 Task：HTTP 侧并发，邮箱侧串行
    //         _ = Handle(http);
    //     }
    // }
    //
    // private async Task Handle(HttpListenerContext http)
    // {
    //     try
    //     {
    //         var cmd = Translate(http);
    //         var reply = await Context.Self.Request(cmd, TimeSpan.FromSeconds(30));
    //         WriteJson(http, 200, reply);
    //     }
    //     catch (Exception e)
    //     {
    //         Context.Error($"admin command failed :{e.Message}");
    //         WriteJson(http, 500, new AdminResponse(false, e.Message));
    //     }
    // }
    //
    // // HTTP -> AdminRequest 的翻译。admin 线的 JSON 形状还没定案, 先占位:
    // // 打进来的请求一律走 Handle 的 catch 变 500
    // private static AdminRequest Translate(HttpListenerContext http) =>
    //     throw new NotImplementedException("admin HTTP protocol is not decided yet");
    //
    // private static void WriteJson(HttpListenerContext http, int status, object body)
    // {
    //     var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
    //
    //     var res = http.Response;
    //     res.StatusCode = status;
    //     res.ContentType = "application/json; charset=utf-8";
    //     res.ContentLength64 = bytes.Length;
    //     res.OutputStream.Write(bytes);
    //     res.Close(); // 不调它客户端收不到完整响应；HttpListener 不会替你收尾
    // }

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
        // TODO 关闭端口
        // _running = false;
        // socket.Stop();
        // await _loop;
        return new StopResponse(true);
    }
}
