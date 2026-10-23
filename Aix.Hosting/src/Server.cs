namespace Aix.Hosting;

public class Server
{
    private const string EnvBasedir = "BASEDIR";
    private const string DefNodeName = "game";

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
    public static void Main(string[] args)
    {
        // 启动流程

        // :: MAIN
        // 读取环境变量
        // 根据参数 或 使用默认参数,定位配置文件
        // 读取配置文件
        // 启动 booter 服务

        var basedir = Environment.GetEnvironmentVariable(EnvBasedir);
        ArgumentException.ThrowIfNullOrEmpty(basedir);

        // :: BOOTER 服务
        // 根据参数 或 使用默认参数,定位 manifest 文件
        // Manifest: 读取 manifest 文件
        // Loader: 根据 manifest 加载程序集
        // ModuleLoadContext: 逐个加载程序集
        // 解析 bootstrap 进行服务编排
    }

    private static void LoadConfig(string basedir, string nodeName)
    {
    }
}
