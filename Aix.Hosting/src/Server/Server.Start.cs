namespace Aix.Hosting.Server;

public sealed partial class Server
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
    private async Task<int> Start(Dictionary<string, string> options)
    {
        var nodeName = options[NodeNameKey];
    }
}
