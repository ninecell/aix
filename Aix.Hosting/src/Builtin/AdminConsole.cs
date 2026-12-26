using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Aix.Core;
using Aix.Hosting.Configs;
using Aix.Http;
using Aix.Service.Messaging;

namespace Aix.Hosting.Builtin;

using Service = Service.Service;

// 接收并执行发给当前节点的管理命令。
[ServiceDescriptor("Aix.AdminConsole", Conf = typeof(NodeSection))]
public class AdminConsole : Service
{
    // 已开始监听管理端口的服务器。
    private HttpServer? _server;

    // 按节点配置启动管理端口监听，监听失败时返回具体原因。
    public override Task<InitResponse> Init(InitRequest request)
    {
        GetConfig(out NodeSection? config);
        if (config is null) throw new Exception("config not found, section: [node]");
        var options = new ServerOption { Port = config.AdminPort };
        var server = new HttpServer(options);
        try
        {
            // 以实际监听为准。先探测再释放端口，另一个进程仍可能抢先启动。
            server.Start(Context.Self);
        }
        catch (Exception e) when (e is HttpListenerException or SocketException)
        {
            // 不把权限不足、句柄无效等其它监听失败误报成端口占用。
            return Task.FromResult(new InitResponse(false)
            {
                Error = $"Cannot listen on admin port {config.AdminPort}: {e.Message}"
            });
        }

        _server = server;
        return Task.FromResult(new InitResponse(true));
    }

    // 处理管理请求，返回命令的退出码、标准输出和错误输出。
    // 注意：只允许执行 admin 下的子命令，不能转而执行普通命令。
    public async Task<HttpResponse> Admin(HttpRequest request)
    {
        return await Execute(request);
    }

    // 停止监听管理端口并等待服务器关闭。
    public override async Task<StopResponse> Stop(StopRequest request)
    {
        await StopServer();
        return new StopResponse(true);
    }

    // 退出服务时确保管理端口已关闭。
    // 说明：直接退出时可能没有收到停止请求，正常停服时则等待同一个关闭任务。
    public override async Task<Response?> Exit(ExitRequest request)
    {
        await StopServer();
        return null;
    }

    // 等待管理服务器关闭，尚未启动时直接返回。
    private Task StopServer()
    {
        return _server?.Stop() ?? Task.CompletedTask;
    }

    // 检查请求格式，在本次请求的加载上下文中执行管理命令。
    private static async Task<HttpResponse> Execute(HttpRequest request)
    {
        if (request.Path != "/")
            return HttpResponse.Error(HttpStatusCode.NotFound, "unknown admin path");
        if (request.Method != HttpMethod.Post.Method)
            return HttpResponse.Error(HttpStatusCode.MethodNotAllowed, "expected POST").WithHeader("Allow", "POST");
        if (!MediaTypeHeaderValue.TryParse(request.Headers["Content-Type"], out var type) ||
            !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            return HttpResponse.Error(HttpStatusCode.UnsupportedMediaType, "expected application/json");

        string[]? args;
        try
        {
            args = JsonSerializer.Deserialize<string[]>(request.Body);
        }
        catch (JsonException)
        {
            return HttpResponse.Error(HttpStatusCode.BadRequest, "expected an array of command arguments");
        }

        if (args is not { Length: > 0 } || args.Contains(null))
            return HttpResponse.Error(HttpStatusCode.BadRequest, "invalid command arguments");

        await using var stdout = new StringWriter();
        await using var stderr = new StringWriter();
        int code;
        try
        {
            using var scope = new NodeCommandScope();
            var commands = scope.Commands.Roots;
            if (!commands.TryGetValue("admin", out var admin))
                return HttpResponse.Error(HttpStatusCode.InternalServerError, "admin commands are not available");
            var ctx = new CommandContext(args, commands) { Output = stdout, Error = stderr };
            code = await CommandRunner.Execute(ctx, scope.Resolve, admin);
        }
        catch (UsageException e)
        {
            return HttpResponse.Error(HttpStatusCode.BadRequest, e.Message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return HttpResponse.Error(HttpStatusCode.InternalServerError, e.Message);
        }

        return HttpResponse.Json(new
        {
            ExitCode = code,
            Ok = code == Command.Ok,
            Output = stdout.ToString(),
            Error = stderr.ToString()
        });
    }
}
