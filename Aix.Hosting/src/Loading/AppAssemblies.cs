using System.Reflection;

namespace Aix.Hosting.Loading;

// apps 侧:装载 + 名册
// 业务程序集装进可卸载的 ALC,可以热更:同 key 换版,旧 ALC 先退役再覆盖
internal static class AppAssemblies
{
    // 活着的模块 ALC, 按组员名拼串登记; 同 key 换版时旧值先退役再覆盖
    private static readonly Dictionary<string, AppLoadContext> Running = new();

    // 已经热更过，等待被回收的 ALC
    private static readonly List<AppLoadContext> Retired = [];

    // 两张表的只读视图, 给测试和将来的巡检看
    internal static IReadOnlyDictionary<string, AppLoadContext> RunningGroups => Running;
    internal static IReadOnlyCollection<AppLoadContext> RetiredGroups => Retired;

    // 装载 apps:分组结果由 AppLoader 算好传入(路径检查、分组、默认侧撞名检查那三步在那边)
    // 必须晚于 libs 装载:业务组解析 lib 名字查的是 LibAssemblies 那张表
    internal static void Load(List<List<DependencyGroups.Item>> groups)
    {
        foreach (var members in groups)
        {
            var alc = LoadAppGroup(members);
            // 基类的 Name 可空,但我们的名字是构造时给的拼串,不会是 null
            var key = alc.Name!;
            if (Running.TryGetValue(key, out var old)) Retired.Add(old);
            Running[key] = alc;
        }
    }

    // 重新装载新的版本(不自动进缓存)
    internal static Dictionary<string, AppLoadContext> Reload(List<List<DependencyGroups.Item>> groups)
    {
        var result = new Dictionary<string, AppLoadContext>();
        foreach (var members in groups)
        {
            var alc = LoadAppGroup(members);
            var key = alc.Name!;
            result[key] = alc;
        }

        return result;
    }

    // apps 装出来的全部程序集(活着的这些, 退役的不算)
    internal static List<Assembly> Assemblies()
    {
        return [.. Running.Values.SelectMany(c => c.Assemblies)];
    }

    // 装一组 apps: 组员名排序拼串当 key, 也就是 ALC 的名字; 同 key 换版旧 ALC 先退役再覆盖
    private static AppLoadContext LoadAppGroup(List<DependencyGroups.Item> members)
    {
        var ordered = Names(members);

        // 同一个 dll 又在 libs 又在 apps:会装出两份 Type 不相等,装载前就报
        foreach (var name in ordered.Where(name => LibAssemblies.TryGet(name, out _)))
            throw new Exception($"assembly '{name}' is in both libs and apps");

        var alc = new AppLoadContext(ordered);
        alc.LoadItems(members);
        return alc;
    }

    // 组员名(不带 .dll)排序:ALC 名字和 Running key 用
    private static List<string> Names(List<DependencyGroups.Item> members)
    {
        return [.. members.Select(m => m.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
    }
}
