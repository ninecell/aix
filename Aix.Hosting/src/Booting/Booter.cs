using Aix.Hosting.Configs;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Booting;

// start server
// 启动流程
// 启动 booter 服务

// :: BOOTER 服务
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// Loader: 根据 manifest 加载程序集
// ModuleLoadContext: 逐个加载程序集
// 解析 bootstrap 进行服务编排
public sealed class Booter
{
    internal Booter(string basedir, string node)
    {
        Basedir = basedir;
        Node = node;
        Config = Configure.Get<ServerSection>("server");
    }

    private string Basedir { get; init; }
    private string Node { get; }

    private ServerSection Config { get; }

    private void ConfigLogger()
    {
    }

    private void LoadAssemblies()
    {
        var manifests = Manifest.Load(Config.Manifest);
        var nodeType = Config.Type;
        manifests.TryGetValue(nodeType, out var manifest);
        if (manifest == null)
            throw new Exception($"no assembly found for {nodeType} in {Config.Manifest}");

        foreach (var assembly in manifest.Assemblies) AppLoader.Load(assembly);
    }

    internal Task<int> Run()
    {
        Config.Validate();
        ConfigLogger();
        LoadAssemblies();
        throw new NotImplementedException();
    }
}
