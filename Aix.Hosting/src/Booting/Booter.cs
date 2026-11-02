using Aix.Hosting.Configs;
using Aix.Hosting.Loading;
using Aix.Logging;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Booting;

// start server
// 启动流程
// 启动 booter 服务

// :: BOOTER 服务
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// AppLoader: 根据 manifest 加载程序集(互相依赖的一组共一个 ALC)
// AppLoadContext: 组内程序集的路由
// 解析 bootstrap 进行服务编排
internal sealed class Booter
{
    private const string LoggerName = "aix.Booter";

    internal Booter(string basedir, string node)
    {
        Basedir = basedir;
        Node = node;
        Config = Configure.Get<ServerSection>(ServerSection.ConfigName);

        Config.Validate();
        Log = CreateLogger();
    }

    private ILogger Log { get; }

    private string Basedir { get; }
    private string Node { get; }

    private ServerSection Config { get; }

    private static ILogger CreateLogger()
    {
        Configure.TryGet<RootOptions>(Logger.ConfigName, out var options);
        Logger.Config(options ?? RootOptions.Default);
        return Logger.Create(LoggerName);
    }

    private void LoadAssemblies()
    {
        var file = Path.Combine(Basedir, Config.Manifest);
        Log.Info($"loading assemblies for {Config.Name} from {file}");
        var manifests = Manifest.Load(file);
        var nodeType = Config.Type;
        manifests.TryGetValue(nodeType, out var manifest);
        if (manifest == null)
            throw new Exception($"no assembly found for {nodeType} in {Config.Manifest}");
        AppLoader.Load(manifest);
    }

    internal Task<int> Run()
    {
        LoadAssemblies();
        throw new NotImplementedException();
    }
}
