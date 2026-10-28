// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cli.Commands;
using Aix.Hosting.Booting;

namespace Aix.Hosting;

[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(Context ctx) : CommandBase(ctx)
{
    [Action(false, Desc = "start server")]
    public Task<int> Start(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null,
        [Desc("assembly manifest, default: manifest.toml")]
        string? manifest = null
    )
    {
        conf ??= $"conf/{name}.toml";
        manifest ??= "manifest.toml";
        var cf = Path.Combine(Context.Basedir, conf);
        var mf = Path.Combine(Context.Basedir, manifest);
        var booter = new Booter(Context.Basedir, name, cf, mf);
        return booter.Run();
    }

    [Action(false, Desc = "stop server")]
    public Task<int> Stop(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        throw new NotImplementedException();
    }
}
