using System.Reflection;

namespace Aix.Hosting.Loading;

// 装载门面:一个入口装一个节点的清单
// 名册与 per-dll ALC 在 Registry, 这里只管先 libs 后 apps 交给它
// 必须 libs 在前:app 解析依赖查的是名册快照, libs 先登记好

internal static class AppLoader
{
    // 装载一个节点的清单:先装 libs,再装 apps
    public static void Load(IReadOnlyList<string> libs, IReadOnlyList<string> apps)
    {
        Registry.LoadLibs(Prepare.Build(libs));
        Registry.LoadApps(Prepare.Build(apps));
    }

    // 名册上全部现役程序集(libs + apps 都在,发现 [Service] 扫两边)
    internal static List<Assembly> Assemblies()
    {
        return Registry.Assemblies();
    }
}
