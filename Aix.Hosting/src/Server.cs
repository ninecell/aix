// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cmd;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;
using Aix.Logging;

namespace Aix.Hosting;

[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(Context ctx) : Command(ctx)
{
    private static string ResolveBasedir()
    {
        return Environment.GetEnvironmentVariable("BASEDIR") is { Length: > 0 } dir
            ? Path.GetFullPath(dir)
            : Directory.GetCurrentDirectory();
    }

    private static void Prepare(string basedir, string name, string mode, string? conf = null)
    {
        var cnf = conf ?? $"conf/{name}.toml";
        Configure.Load(basedir, cnf);

        Configure.TryGet<NodeSection>(out var cfg);
        if (cfg is null) throw new Exception("config is required, section: [node].");

        // mode 只从命令行来:写进配置,后面所有地方统一从配置读
        Node.SetMode(mode);
        Configure.TryGet<LoggerSection>(out var section);
        Logger.Config(section ?? LoggerSection.Default);
    }

    // 启动服务器
    [Action("start server")]
    public async Task<int> Start(
        [Desc("server name")] string name,
        [Desc("start mode")] string mode = Modes.Run,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        // --mode= 传成空串在这拦,别把空值写进配置
        if (string.IsNullOrWhiteSpace(mode)) throw new Exception("mode is required");
        var basedir = ResolveBasedir();
        Prepare(basedir, name, mode, conf);

        // Run 管节点的一辈子(boot → 挂住等停止信号 → 收尾);这里只管把日志冲干净
        var booter = new Booter(basedir, name);
        try
        {
            return await booter.Run();
        }
        finally
        {
            // 文件输出有自己的写线程:不管正常停还是起挂了,把没落盘的冲完再退
            Logger.Dispose();
        }
    }

    // 停止服务器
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

    [Action("server admin")]
    public Task<int> Admin(
        [Desc("server name")] string name,
        [Desc("action and params")] params string[] args)
    {
        throw new NotImplementedException();
    }
}
