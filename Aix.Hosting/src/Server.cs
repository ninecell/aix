// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cli.Commands;
using Aix.Conf;
using Aix.Hosting.Booting;

namespace Aix.Hosting;

[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(Context ctx) : CommandBase(ctx)
{
    // 加载服务器配置文件
    private string LoadServerConfig(string node, string? conf = null)
    {
        var file = string.IsNullOrEmpty(conf) ? $"conf/{node}.toml" : conf;
        var param = new Dictionary<string, string>
        {
            ["basedir"] = Context.Basedir,
            ["node"] = node
        };
        var variables = ConfigVariables.FromDictionary(param);
        var cf = Path.Combine(Context.Basedir, file);
        Config.Load(ConfigSpaces.Main, cf, new LoadOptions { Variables = variables });
        return cf;
    }

    [Action(false, Desc = "start server")]
    public Task<int> Start(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null,
        [Desc("assembly manifest, default: manifest.toml")]
        string? manifest = null
    )
    {
        LoadServerConfig(name, conf);

        manifest ??= "manifest.toml";
        var booter = new Booter(Context.Basedir, name, manifest);
        return booter.Run();
    }

    [Action(false, Desc = "stop server")]
    public Task<int> Stop(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        LoadServerConfig(name, conf);
        throw new NotImplementedException();
    }
}
