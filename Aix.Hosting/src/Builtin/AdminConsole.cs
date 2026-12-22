using System.Net;
using System.Reflection;
using System.Text.Json;
using Aix.Alc;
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
        // request.Body 类似: ["player", "kickoff", "--id=1", "--id=2", "--timeout=3"]
        // 参考: Commands/Admin.cs: Send()
        var args = JsonSerializer.Deserialize<string[]>(request.Body);
        var admin = Cmd.Commands.Get("admin");
        if (admin is null)
            return new HttpResponse(HttpStatusCode.InternalServerError)
                .WithBody("admin commands are not available");

        int code;
        try
        {
            var ctx = new CommandContext(args);
            // TODO: 不能只返回 code，要将内容返回过来
            code = await CommandRunner.Execute(ctx, ResolveAssembly, admin);
        }
        catch (UsageException e)
        {
            return new HttpResponse(HttpStatusCode.BadRequest).WithBody(e.Message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new HttpResponse(HttpStatusCode.InternalServerError).WithBody(e.Message);
        }

        return new HttpResponse().WithBody(code);
    }

    private static Assembly ResolveAssembly(CommandInfo cmd)
    {
        // 部署目录里可能还有其它节点的命令，不能因为一次请求就把它们加载进当前节点。
        return Assemblies.Get(cmd.AsmName)
               ?? throw new UsageException($"command '{cmd.Path}' is not loaded on this node");
    }
}
