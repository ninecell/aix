// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cmd;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;

namespace Aix.Hosting.Commands;

// 提供节点的启动和停止命令。
[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(CommandContext ctx) : Command(ctx)
{
    // 取得节点基准目录的绝对路径，未设置 BASEDIR 时使用当前目录。
    internal static string ResolveBasedir()
    {
        return Environment.GetEnvironmentVariable("BASEDIR") is { Length: > 0 } dir
            ? Path.GetFullPath(dir)
            : Directory.GetCurrentDirectory();
    }

    // 加载节点配置，设置启动模式并初始化日志。
    private static void Prepare(string basedir, string name, string mode, string? conf = null)
    {
        var cnf = conf ?? $"conf/{name}.toml";
        var config = ConfigSpaces.LoadMain(basedir, cnf);

        config.TryGet<NodeSection>(out var cfg);
        if (cfg is null) throw new Exception("config is required, section: [node].");

        // 启动模式以命令行参数为准，覆盖配置文件中的值后各处只需读取配置。
        Node.SetMode(mode);
        Node.Check();

        config.TryGet<LoggerSection>(out var section);
        var logging = section ?? LoggerSection.Default;
        // 日志工厂会长期引用输出对象，因此使用无需热更新的 Aix.Serilog 实现。
        LoggerFactory.Config(logging, new SerilogProvider(logging));
    }

    // 按指定配置启动节点，正常停止后返回 0。
    // 说明：未指定 conf 时读取基准目录下的 conf/<name>.toml，编排方法由 [node].type 决定。
    [Action("start server")]
    public async Task<int> Start(
        [Desc("server name")] string name,
        [Desc("start mode")] string mode = Modes.Run,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        if (string.IsNullOrWhiteSpace(mode)) throw new Exception("mode is required");
        var basedir = ResolveBasedir();
        Prepare(basedir, name, mode, conf);

        try
        {
            var booter = new Booter(basedir, name);
            return await booter.Run();
        }
        finally
        {
            // 日志文件由后台线程写入，即使启动失败也要等剩余日志写完再退出。
            LoggerFactory.Dispose();
        }
    }

    // 提供停止指定节点的命令入口。
    // 注意：停止操作尚未实现，加载配置后会抛出 NotImplementedException。
    [Action("stop server")]
    public Task<int> Stop(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        var basedir = ResolveBasedir();
        Prepare(basedir, name, Modes.Run, conf);
        throw new NotImplementedException();
    }
}
