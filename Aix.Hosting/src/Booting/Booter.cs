using Aix.Cli.Commands;

namespace Aix.Hosting.Booting;

public sealed class Booter(Server server)
{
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
    internal Task<int> Run(Context ctx)
    {
        throw new NotImplementedException();
    }
}
