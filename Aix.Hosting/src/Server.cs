// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cli.Commands;
using Aix.Hosting.Booting;

namespace Aix.Hosting;

[Command("start", Desc = "start server")]
public sealed class Server : ICommand
{
    // 默认值留给 Server 统一填:conf 的默认依赖 node,属性初始化器引用不了别的属性
    [Option("basedir", Desc = "node base directory")]
    public string Basedir { get; set; } = "";

    [Option("node", Desc = "node name, default: game")]
    public string Node { get; set; } = "";

    [Option("conf", Desc = "node config file, default: conf/<node>.toml")]
    public string Conf { get; set; } = "";

    [Option("manifest", Desc = "node manifest file, default: manifest.toml")]
    public string Manifest { get; set; } = "";

    public Task<int> Execute(Context ctx)
    {
        // Booter.Run 本身就是 Task<int>,直接转发,不用 async 包一层
        return new Booter(this).Run(ctx);
    }
}
