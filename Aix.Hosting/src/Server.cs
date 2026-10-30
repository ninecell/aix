// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cli.Commands;
using Aix.Hosting.Booting;

namespace Aix.Hosting;

[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(Context ctx) : CommandBase(ctx)
{
    // 启动服务器
    [Action(false, Desc = "start server")]
    public Task<int> Start(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        conf ??= $"conf/{name}.toml";
        Configure.Load(Context.Basedir, conf);
        var booter = new Booter(Context.Basedir, name);
        return booter.Run();
    }

    // 停止服务器
    [Action(false, Desc = "stop server")]
    public Task<int> Stop(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        conf ??= $"conf/{name}.toml";
        Configure.Load(Context.Basedir, conf);
        throw new NotImplementedException();
    }
}
