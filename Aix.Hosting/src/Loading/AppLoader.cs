namespace Aix.Hosting.Loading;

// 应用层 程序集 加载模块
// 应用层的程序集，都要求是可以热更的
// 因此需要使用单独的 ALC 来加载
// 参见 AppLoadContext

internal static class AppLoader
{
    // 活着的模块 ALC, 按模块名登记;
    private static readonly Dictionary<string, AppLoadContext> Running = new();

    // 已经热更过，等待被回收的 MLC
    private static readonly List<AppLoadContext> Retired = new();

    // 从给定路径中扫描,并构建和加载程序集
    // 注: 热更前后的 path 必须保持一致,否则会导致旧的 ACL 缓存始终无法释放
    public static AppLoadContext Load(string path)
    {
        var alc = new AppLoadContext(path);
        Running[path] = alc;
        return alc;
    }
}
