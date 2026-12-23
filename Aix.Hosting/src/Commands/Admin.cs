using System.Net.Http.Json;
using System.Text.Json;
using Aix.Cmd;
using Aix.Conf;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Commands;

[Command("admin", Desc = "run a command on a running node", ForwardChildren = true)]
public sealed class Admin(CommandContext ctx) : Command(ctx)
{
    // 管理请求只能发给配置指定的本机端口，不能经代理或重定向转发到别处。
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(35) };

    [Action("list available admin commands")]
    public int List()
    {
        ListChildren(CommandContext.Commands["admin"], "");
        return Ok;
    }

    private void ListChildren(CommandInfo parent, string prefix)
    {
        foreach (var child in parent.Children)
        {
            var path = prefix + child.Name;
            foreach (var action in child.Actions)
            {
                var name = action.Default ? path : $"{path} {action.Name}";
                WriteLine(action.Desc.Length == 0 ? name : $"{name}  {action.Desc}");
            }

            ListChildren(child, path + " ");
        }
    }

    [Action("aix admin --node=<node> <command> [arguments...]", Default = true, Raw = true)]
    public async Task<int> Run(string[] args)
    {
        // 只取第一个词，后面的选项属于子命令。
        const string prefix = "--node=";
        if (args.Length == 0 || !args[0].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UsageException("expected --node=<node> before the admin command");
        var node = args[0][prefix.Length..];
        if (string.IsNullOrWhiteSpace(node) || node.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new UsageException("invalid node name");
        if (args.Length == 1) throw new UsageException("expected an admin command after --node");

        var basedir = Server.ResolveBasedir();
        var variables = Variables.FromDictionary(new Dictionary<string, string> { ["basedir"] = basedir });
        var config = Config.Load(Path.Combine(basedir, "conf", $"{node}.toml"),
            new LoadOptions { Variables = variables });
        var port = config.Get<NodeSection>().AdminPort;
        return await Send(port, args[1..]);
    }

    private async Task<int> Send(int port, string[] args)
    {
        try
        {
            using var response = await Client.PostAsJsonAsync($"http://127.0.0.1:{port}/", args);
            var reply = await response.Content.ReadFromJsonAsync<Reply>();
            if (!response.IsSuccessStatusCode)
            {
                WriteError($"admin HTTP {(int)response.StatusCode}: {reply?.Error ?? response.ReasonPhrase}");
                return response.StatusCode == System.Net.HttpStatusCode.BadRequest ? Invalid : Error;
            }

            if (reply?.ExitCode is not { } code || reply.Output is null || reply.Ok != (code == Ok))
                throw new JsonException();

            // 服务端已保留换行，不能再用 WriteLine 多加一行。
            CommandContext.Output.Write(reply.Output);
            CommandContext.Error.Write(reply.Error);
            return code;
        }
        catch (OperationCanceledException)
        {
            WriteError("admin request timed out");
        }
        catch (HttpRequestException e)
        {
            WriteError($"admin request failed on port {port}: {e.Message}");
        }
        catch (JsonException)
        {
            WriteError("invalid admin response");
        }

        return Error;
    }

    private sealed record Reply(int? ExitCode, string? Output, string? Error, bool? Ok);
}
