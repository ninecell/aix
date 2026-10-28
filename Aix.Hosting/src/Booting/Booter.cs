using Aix.Cli.Commands;

namespace Aix.Hosting.Booting;

// start server
// 启动流程
// 读取配置文件
// 启动 booter 服务

// :: BOOTER 服务
// 根据参数 或 使用默认参数,定位 manifest 文件
// Manifest: 读取 manifest 文件
// Loader: 根据 manifest 加载程序集
// ModuleLoadContext: 逐个加载程序集
// 解析 bootstrap 进行服务编排
public sealed class Booter(string basedir, string node, string conf, string manifest)
{
    private string Basedir { get; init; } = basedir;
    private string Node { get; init; } = node;
    private string Conf { get; init; } = conf;
    private string Manifest { get; init; } = manifest;

    internal Task<int> Run()
    {
        throw new NotImplementedException();
    }
}
