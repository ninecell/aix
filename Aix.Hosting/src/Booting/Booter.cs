using System.Reflection;
using Aix.Core;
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

    // 加载业务程序集
    // 不会加载 aix 框架及更底层框架的程序集
    // 这些程序集由 Default ALC, 在 aix start 的时候就由 .NET 运行时默认加载了
    // 所以 aix 及底层框架程序集，是无法热更的
    // 但这里加载的程序集，是我们自定义的 ALC，所以是可以热更的
    private List<Assembly> LoadAssemblies()
    {
        var file = Path.Combine(Basedir, Config.Manifest);
        Log.Info($"loading assemblies for {Config.Name} from {file}");
        var manifests = Manifest.Load(file);
        var nodeType = Config.Type;
        manifests.TryGetValue(nodeType, out var manifest);
        if (manifest == null)
            throw new Exception($"no assembly found for {nodeType} in {Config.Manifest}");
        AppLoader.Load(manifest);
        return AppLoader.Assemblies();
    }

    internal async Task<int> Run()
    {
        var assemblies = LoadAssemblies();
        // assemblies 只包含业务程序集
        // 所以还得把 aix 框架的程序集加载进来
        // 后续如果还有 aix 组件，里面也有 service 需要扫描的话
        // 还得再想办法
        List<Assembly> composed = [.. assemblies, typeof(Bootstrapper).Assembly];
        var services = Services.Discover(composed);
        var bootstrap = await Services.New<Bootstrapper>(null);
        // 串行等待启动结果
        var result = await bootstrap.Request(new BootRequest());
        throw new NotImplementedException();
    }
}
