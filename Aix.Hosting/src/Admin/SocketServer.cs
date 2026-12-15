using System.Net;
using System.Text.Json;
using Aix.Core.Messaging;
using Aix.Core.Runtime;

namespace Aix.Hosting.Admin;

// admin console http server

internal class SocketServer
{
    private static Task _loop = Task.CompletedTask;
    private static volatile bool _running;
    private static HttpListener Socket = null!;

    internal SocketServer(int port)
    {
        Socket = new HttpListener();
        Socket.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    internal async void Start()
    {
        Socket.Start();
        _running = true;
        _loop = RunLoop();
    }


    private async Task RunLoop()
    {
        while (_running)
        {
            HttpListenerContext http;
            try
            {
                http = await Socket.GetContextAsync();
            }
            catch (Exception) when (!_running)
            {
                Context.Current!.Warn("admin console stopped");
                break;
            }
            catch (Exception e)
            {
                Context.Current!.Error($"admin socket accept error :{e.Message}");
                continue;
            }

            // 每请求一个 Task：HTTP 侧并发，邮箱侧串行
            _ = Handle(http);
        }
    }

    private async Task Handle(HttpListenerContext http)
    {
        try
        {
            var cmd = Translate(http);
            var reply = await Context.Self.Request(cmd, TimeSpan.FromSeconds(30));
            WriteJson(http, 200, reply);
        }
        catch (Exception e)
        {
            Context.Current!.Error($"admin command failed :{e.Message}");
            WriteJson(http, 500, new AdminResponse(false, e.Message));
        }
    }

    // HTTP -> AdminRequest 的翻译。admin 线的 JSON 形状还没定案, 先占位:
    // 打进来的请求一律走 Handle 的 catch 变 500
    private static AdminRequest Translate(HttpListenerContext http)
    {
        throw new NotImplementedException("admin HTTP protocol is not decided yet");
    }

    private static void WriteJson(HttpListenerContext http, int status, object body)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);

        var res = http.Response;
        res.StatusCode = status;
        res.ContentType = "application/json; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes);
        res.Close(); // 不调它客户端收不到完整响应；HttpListener 不会替你收尾
    }

    internal async void Stop()
    {
        // TODO 关闭端口
        _running = false;
        Socket.Stop();
        await _loop;
    }
}
