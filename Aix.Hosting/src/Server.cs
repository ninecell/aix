// ReSharper disable MemberCanBeMadePrivate.Global

using Aix.Cli.Commands;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Logging.Options;

namespace Aix.Hosting;

[Command("server", Desc = "server control")]
// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Server(Context ctx) : Command(ctx)
{
    // prepare the server config
    private void PrepareConfig(string conf, string mode)
    {
        Configure.Load(Context.Basedir, conf);
        // mode 只从命令行来:写进配置,后面所有地方统一从配置读
        Configure.Set($"{NodeSection.ConfigName}.mode", mode);

        // configure logger
        Configure.TryGet<RootOptions>(Logger.ConfigName, out var options);
        Logger.Config(options ?? RootOptions.Default);
    }

    // 启动服务器
    [Action(false, Desc = "start server")]
    public async Task<int> Start(
        [Desc("server name")] string name,
        [Desc("start mode")] string mode = Modes.Run,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        // --mode= 传成空串在这拦,别把空值写进配置
        if (string.IsNullOrWhiteSpace(mode))
            throw new Exception("mode is required");
        PrepareConfig(conf ?? $"conf/{name}.toml", mode);

        // Run 管节点的一辈子(boot → 挂住等停止信号 → 收尾);这里只管把日志冲干净
        var booter = new Booter(Context.Basedir, name);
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
    [Action(false, Desc = "stop server")]
    public Task<int> Stop(
        [Desc("server name")] string name,
        [Desc("server config, default: conf/<server>.toml")]
        string? conf = null
    )
    {
        PrepareConfig(conf ?? $"conf/{name}.toml", Modes.Run);
        throw new NotImplementedException();
    }
}
