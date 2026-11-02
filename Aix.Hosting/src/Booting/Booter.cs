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
public sealed class Booter
{
    private static ILogger? _logger;

    internal Booter(string basedir, string node)
    {
        Basedir = basedir;
        Node = node;
        Config = Configure.Get<ServerSection>(ServerSection.ConfigSectionName);
    }

    private string Basedir { get; }
    private string Node { get; }

    private ServerSection Config { get; }

    private static void ConfigLogger()
    {
        Configure.TryGet<RootOptions>(Logger.ConfigName, out var options);
        Logger.Config(options ?? RootOptions.Default);
        _logger = Logger.Create("aix.Hosting.Booter");
    }

    private void LoadAssemblies()
    {
        var manifests = Manifest.Load(Path.Combine(Basedir, Config.Manifest));
        var nodeType = Config.Type;
        manifests.TryGetValue(nodeType, out var manifest);
        if (manifest == null)
            throw new Exception($"no assembly found for {nodeType} in {Config.Manifest}");
        AppLoader.Load(manifest);
    }

    internal Task<int> Run()
    {
        Config.Validate();
        ConfigLogger();
        LoadAssemblies();
        throw new NotImplementedException();
    }
}
