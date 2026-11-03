using System.Reflection;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Loading;

// 应用层 程序集 加载模块
// 应用层的程序集，都要求是可以热更的
// 因此需要使用单独的 ALC 来加载
// 参见 AppLoadContext

internal static class AppLoader
{
    // 活着的模块 ALC, 按组员名拼串登记; 同 key 换版时旧值先退役再覆盖
    private static readonly Dictionary<string, AppLoadContext> Running = new();

    // 已经热更过，等待被回收的 ALC
    private static readonly List<AppLoadContext> Retired = new();

    // 两张表的只读视图, 给测试和将来的巡检看
    internal static IReadOnlyDictionary<string, AppLoadContext> RunningGroups => Running;
    internal static IReadOnlyCollection<AppLoadContext> RetiredGroups => Retired;

    // 装载一个节点的程序集清单: 全路径门禁 -> 依赖分组 -> 挡掉归默认 ALC 管的 -> 一组一个 ALC 装载
    public static void Load(Manifest manifest)
    {
        var files = manifest.Assemblies.Select(FullPath).ToList();
        var groups = DependencyGroups.Build(files);
        DefaultAssemblies.Reject(groups.SelectMany(g => g));
        foreach (var members in groups)
            LoadGroup(members);
    }

    // 获取当前运行的程序集列表
    internal static List<Assembly> Assemblies()
    {
        return [.. Running.Values.SelectMany(c => c.Assemblies)];
    }

    // manifest 里的 assemblies 必须是全路径
    private static string FullPath(string entry)
    {
        return !Path.IsPathFullyQualified(entry)
            ? throw new Exception($"manifest assembly path is not absolute: '{entry}'")
            : Path.GetFullPath(entry);
    }

    // 装一组: 组员名排序拼串当 key, 组内逐个显式装载; 同 key 换版旧 ALC 先退役再覆盖
    private static void LoadGroup(List<DependencyGroups.Item> members)
    {
        var ordered = members.Select(m => m.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join(";", ordered);
        var alc = new AppLoadContext(ordered);
        foreach (var item in members)
        {
            Assembly asm;
            try
            {
                asm = alc.LoadFromAssemblyPath(item.File);
            }
            catch (Exception e)
            {
                throw new Exception($"failed to load '{item.File}' from manifest", e);
            }

            // 装出来的名字和元数据对不上 = 读元数据和装载之间文件被换了
            if (!string.Equals(asm.GetName().Name, item.Name, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"file '{item.File}' no longer contains assembly '{item.Name}'");
        }

        if (Running.TryGetValue(key, out var old)) Retired.Add(old);
        Running[key] = alc;
    }
}
