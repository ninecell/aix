using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using Aix.Alc;
using Aix.Cmd;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;
using Aix.Http;
using Aix.Service.Messaging;

namespace Aix.Hosting.Builtin;

using Service = Service.Service;

// 在本机回环地址上接收并执行当前节点的管理命令。
[ServiceDescriptor("Aix.AdminConsole", Conf = typeof(NodeSection))]
public class AdminConsole : Service
{
    private const string AdminCommandName = "admin";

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
    // 说明：非零退出码属于命令执行结果，不表示请求格式错误。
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

    // 管理命令的程序集加载器，在执行命令前按节点当前的装载计划选择程序集。
    // 说明：内置命令复用当前的 Aix.Hosting，业务命令只允许从节点选中的入口独立加载。
    // 返回命令所在的程序集。新建的 context 由命令执行器释放，复用程序集时为 null。
    private static Assembly LoadCommand(CommandInfo command, out AssemblyContext? context)
    {
        // 内置命令也要检查节点是否就绪，不能在停服后绕过此检查。
        var node = NodeAssemblies.Current;
        var self = typeof(AdminConsole).Assembly.GetName().Name;
        context = null;
        // 如果是 Aix.Hosting 内置命令，则返回当前程序集
        var isCurrentAssembly = string.Equals(command.AsmName, self, StringComparison.OrdinalIgnoreCase);
        if (isCurrentAssembly) return typeof(AdminConsole).Assembly;

        context = node.Get(command.AsmName).CreateContext(command.Path);
        return context.Require(command.AsmName);
    }

    // 校验管理请求并执行命令，返回命令结果或相应的错误响应。
    private async Task<HttpResponse> Execute(HttpRequest request)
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
            var ctx = new CommandContext(args, LoadCommand) { Output = stdout, Error = stderr };
            var commands = Cmd.Commands.Get(AdminCommandName);
            code = await commands.Execute(ctx);
        }
        catch (UsageException e)
        {
            return HttpResponse.Error(HttpStatusCode.BadRequest, e.Message);
        }
        catch (NodeNotReadyException e)
        {
            return HttpResponse.Error(HttpStatusCode.ServiceUnavailable, e.Message);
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
