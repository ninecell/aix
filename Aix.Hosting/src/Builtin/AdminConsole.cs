using System.Net;
using System.Net.Http.Headers;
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
        _server = new HttpServer(options);
        _server.Start(Context.Self);
        return Task.FromResult(new InitResponse(true));
    }

    // HTTP 只传命令词。只允许从启动时发现的 admin 子命令开始查找，不允许退回普通命令。
    public async Task<HttpResponse> Admin(HttpRequest request)
    {
        return await Execute(request);
    }

    public override async Task<StopResponse> Stop(StopRequest request)
    {
        if (_server is not null) await _server.Stop();
        return new StopResponse(true);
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
        var admin = Cmd.Commands.Get("admin");
        if (admin is null)
            return HttpResponse.Error(HttpStatusCode.InternalServerError, "admin commands are not available");

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int code;
        try
        {
            var ctx = new CommandContext(args) { Output = stdout, Error = stderr };
            using var scope = new NodeCommandScope();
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
