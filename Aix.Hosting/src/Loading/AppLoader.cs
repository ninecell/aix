using System.Reflection;

namespace Aix.Hosting.Loading;

// 装载门面:一个入口装一个节点的清单
// libs 和 apps 各自的装载和名册在 LibAssemblies / AppAssemblies
// 这里只管把清单算成待装的分组,再按先 libs 后 apps 交给两个模块
// 参见 AppLoadContext

internal static class AppLoader
{
    // 装载一个节点的清单:先装 libs,再装 apps
    // 必须 libs 在前:业务组解析 libs 里的程序集名时,登记表要已经灌好
    public static void Load(IReadOnlyList<string> libs, IReadOnlyList<string> apps)
    {
        LibAssemblies.Load(Prepare(libs));
        AppAssemblies.Load(Prepare(apps));
    }

    // 获取当前运行的程序集列表(libs + apps 都在,发现 [Service] 要扫两边)
    internal static List<Assembly> Assemblies()
    {
        return [.. LibAssemblies.Assemblies(), .. AppAssemblies.Assemblies()];
    }

    // manifest 里的 assemblies 必须是全路径
    private static string FullPath(string entry)
    {
        return !Path.IsPathFullyQualified(entry)
            ? throw new Exception($"manifest assembly path is not absolute: '{entry}'")
            : Path.GetFullPath(entry);
    }

    // 备好待装的分组, libs 和 apps 共用三步:
    // 路径必须是全路径 -> 按引用依赖分组 -> 名字已被默认 ALC 一侧占用的报错
    private static List<List<DependencyGroups.Item>> Prepare(IReadOnlyList<string> files)
    {
        var full = files.Select(FullPath).ToList();
        var groups = DependencyGroups.Build(full);
        DefaultAssemblies.Reject(groups.SelectMany(g => g));
        return groups;
    }
}
