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

[ServiceDescriptor("Aix.AdminConsole", Conf = typeof(NodeSection))]
public class AdminConsole : Service
{
    private HttpServer? _server;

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

    // HTTP 只传命令词。只允许从启动时发现的 admin 子命令开始查找，不允许退回普通命令。
    public async Task<HttpResponse> Admin(HttpRequest request)
    {
        return await Execute(request);
    }

    public override async Task<StopResponse> Stop(StopRequest request)
    {
        await StopServer();
        return new StopResponse(true);
    }

    // 直接退出不会先收到 Stop；正常停止后再次等待同一个关闭任务。
    public override async Task<Response?> Exit(ExitRequest request)
    {
        await StopServer();
        return null;
    }

    private Task StopServer()
    {
        return _server?.Stop() ?? Task.CompletedTask;
    }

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
