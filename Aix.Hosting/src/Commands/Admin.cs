using System.Net.Http.Json;
using System.Text.Json;
using Aix.Cmd;
using Aix.Conf;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Commands;

[Command("admin", Desc = "run a command on a running node", ForwardChildren = true)]
public sealed class Admin(Context ctx) : Command(ctx)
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
        ListChildren(Context.Commands["admin"], "");
        return Ok;
    }

    private static void ListChildren(CommandInfo parent, string prefix)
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

    [Action("aix admin --name=<node> <command> [arguments...]", Default = true, Raw = true)]
    public async Task<int> Run(string[] args)
    {
        // 只取第一个词。后面的 --name 也可能是业务命令自己的选项。
        const string prefix = "--name=";
        if (args.Length == 0 || !args[0].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UsageException("expected --name=<node> before the admin command");
        var name = args[0][prefix.Length..];
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new UsageException("invalid node name for --name");
        if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]) || args[1].StartsWith("--", StringComparison.Ordinal))
            throw new UsageException("expected an admin command after --name");

        var basedir = Server.ResolveBasedir();
        var variables = Variables.FromDictionary(new Dictionary<string, string> { ["basedir"] = basedir });
        var config = Config.Load(Path.Combine(basedir, "conf", $"{name}.toml"), new LoadOptions { Variables = variables });
        var port = config.Get<NodeSection>().AdminPort;
        if (port is < 1 or > 65535) throw new Exception("invalid node.adminPort");
        return await Send(port, args[1..]);
    }

    private sealed record Reply(int? ExitCode, string? Output, string? Error, bool? Ok);

    private static async Task<int> Send(int port, string[] args)
    {
        try
        {
            using var response = await Client.PostAsJsonAsync($"http://127.0.0.1:{port}/", new { args });
            var reply = await response.Content.ReadFromJsonAsync<Reply>();
            if (reply?.ExitCode is not int code || reply.Output is null || reply.Ok != (code == Ok))
                throw new JsonException();
            if (!response.IsSuccessStatusCode)
            {
                WriteError($"admin HTTP {(int)response.StatusCode}: {reply.Error}");
                return Error;
            }

            // 服务端已保留换行，不能再用 WriteLine 多加一行。
            Console.Out.Write(reply.Output);
            Console.Error.Write(reply.Error);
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
}
