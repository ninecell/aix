using System.Reflection;
using Aix.Config;

namespace Aix.Hosting.Server;

public sealed partial class Server(string basedir)
{
    private const string DefaultNodeName = "game";
    private const string DefaultCommand = "start";
    private const string DefaultManifest = "manifest.toml";

    private const string OptionPrefix = "--";

    // keys for options
    private const string BasedirKey = "basedir";
    private const string NodeNameKey = "node";
    private const string NodeConfKey = "conf";
    private const string NodeManifestKey = "manifest";

    // exit codes
    private const int OK = 0;
    private const int Err = 1;

    // base dir
    private readonly string basedir = basedir;

    private (string, Dictionary<string, string>) ParseArgs(string[] args)
    {
        var commands = new List<string>();
        var options = new Dictionary<string, string>();
        options.TryAdd(BasedirKey, basedir);

        foreach (var arg in args)
            if (!arg.StartsWith(OptionPrefix))
            {
                commands.Add(arg);
            }
            else
            {
                // --node=game -> node=game
                var body = arg[2..];
                var pos = body.IndexOf('=');
                if (pos < 0) options[body] = "true";
                else options[body[..pos]] = body[(pos + 1)..];
            }

        // fill in default options
        options.TryAdd(NodeNameKey, DefaultNodeName);
        options.TryAdd(NodeConfKey, $"conf/{options[NodeNameKey]}.toml");
        options.TryAdd(NodeManifestKey, DefaultManifest);

        return commands.Count switch
        {
            0 => (DefaultCommand, options),
            1 => (commands[0], options),
            _ => throw new Exception($"too many commands specified: {string.Join(",", commands)}")
        };
    }

    private void LoadConfig(Dictionary<string, string> options)
    {
        var file = Path.Combine(basedir, options[NodeNameKey]);
        if (!File.Exists(file)) throw new Exception($"config file not found: {file}");
        Config.Config.Load(file, ConfigVariables.FromDictionary(options));
    }

    // 节点启动主程序
    // 环境变量:
    // BASEDIR: 当前启动的节点的基准目录
    // 参数:
    // -node=<node-name>: 节点名,必须
    // -conf=<node-config>: 节点配置,可选,默认: BASEDIR/conf/<node>.toml
    // -manifest=<node-manifest>: 节点程序集,可选,默认: BASEDIR/manifest.toml
    // <command> 节点操作指令,必须
    //   start: 启动节点
    //   stop: 停止节点
    //   restart: 重启
    //   reload: 热更
    public async Task<int> Run(string[] args)
    {
        var (cmd, options) = ParseArgs(args);
        var name = char.ToUpperInvariant(cmd[0]) + cmd[1..];
        var method = typeof(Server).GetMethod(name, BindingFlags.Static);
        if (method is null)
            throw new Exception($"unknown command: {cmd}");

        LoadConfig(options);
        var task = (Task<int>)method.Invoke(this, [options])!;
        return await task;
    }
}
