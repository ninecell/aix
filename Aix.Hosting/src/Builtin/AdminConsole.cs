using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Admin;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Builtin;

[Service("Aix.AdminConsole", Conf = typeof(NodeSection))]
public class AdminConsole : ServiceBase
{
    private HttpServer? _server;

    protected override Task<InitResponse> Init(InitRequest request)
    {
        GetConfig(out NodeSection? config);
        if (config is null) throw new Exception("config not found, section: [node]");

        var server = new HttpServer(config.AdminPort, Context.Self);
        server.Start();
        _server = server;
        return Task.FromResult(new InitResponse(true));
    }

    // HTTP 只传命令词。只允许从启动时发现的 admin 子命令开始查找，不允许退回普通命令。
    public async Task<AdminResponse> Admin(AdminRequest request)
    {
        if (_server is null || !_server.TryBegin(request))
            return new AdminResponse(false, "admin request expired or server stopped");
        var admin = Cmd.Commands.Get("admin");
        if (admin is null) return new AdminResponse(false, "admin commands are not available");

        using var output = new CommandOutput();
        int code;
        try
        {
            var ctx = new Cmd.Context(request.Args);
            code = await CommandRunner.Execute(ctx, ResolveAssembly, admin);
        }
        catch (UsageException e)
        {
            Command.WriteError(e.Message);
            code = Command.Invalid;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Context.Error(e, "admin command failed");
            Command.WriteError("admin command failed");
            code = Command.Error;
        }
        var (text, error) = output.Finish();
        return new AdminResponse(code == Command.Ok, error) { ExitCode = code, Output = text };
    }

    private static Assembly ResolveAssembly(CommandInfo cmd)
    {
        // 部署目录里可能还有其它节点的命令，不能因为一次请求就把它们加载进当前节点。
        return Assemblies.Get(cmd.AsmName)
               ?? throw new UsageException($"command '{cmd.Path}' is not loaded on this node");
    }

    protected override Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // TODO: 处理 HttpServer 的热更
        return Task.FromResult(new ReloadResponse(true));
    }

    protected override async Task<StopResponse> Stop(StopRequest request)
    {
        if (_server is not null) await _server.Stop();
        return new StopResponse(true);
    }
}
