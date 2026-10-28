using Aix.Core.Loading;

namespace Aix.Hosting;

// app/node root assembly loader

public class Loader
{
    // 活着的模块 ALC, 按模块名登记;换版收尾时拿来卸载
    private static readonly Dictionary<string, ModuleLoadContext> Loaded = new();

    // 从给定路径中扫描,并构建和加载程序集
    // 注: 热更前后的 path 必须保持一致,否则会导致旧的 ACL 缓存始终无法释放
    public static ModuleLoadContext Load(string path)
    {
        var alc = new ModuleLoadContext(path);
        Loaded[path] = alc;
        return alc;
    }
}
