using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Aix.Hosting.Loading;

// libs 侧:装载 + 名字登记表
// 装进独立 ALC,装一次到进程退出,不热更,要改就是重新部署、重启进程
// 登记表给业务 ALC 解析组外名字用:拿到的是 libs 那份,不会装出第二份
internal static class LibAssemblies
{
    private static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.OrdinalIgnoreCase);

    // libs 的 ALC,一组一个,给 Assemblies() 枚举用
    private static readonly List<AppLoadContext> Groups = [];

    // 装载 libs:分组结果由 AppLoader 算好传入(路径检查、分组、默认侧撞名检查那三步在那边)
    // 必须先于 apps 装载:业务组解析 lib 名字查的是这张表
    internal static void Load(List<List<DependencyGroups.Item>> groups)
    {
        foreach (var members in groups)
        {
            // 装载前先对照登记表,重装说明 boot 流程出了问题(libs 装一次到进程退出)
            foreach (var item in members.Where(item => TryGet(item.Name, out _)))
                throw new Exception($"lib assembly '{item.Name}' is already loaded");

            // 名字只当诊断用,lib 侧没有 Running key,不用排序
            var alc = new AppLoadContext([.. members.Select(m => m.Name)]);
            foreach (var asm in alc.LoadItems(members))
                Register(asm);
            Groups.Add(alc);
        }
    }

    // libs 装出来的全部程序集
    internal static List<Assembly> Assemblies()
    {
        return [.. Groups.SelectMany(c => c.Assemblies)];
    }

    // 再查一遍,和上面的预检是同一件事,防的是绕过预检的路径
    public static void Register(Assembly asm)
    {
        // 装出来的程序集, 名字不会是 null
        var name = asm.GetName().Name!;
        if (!Loaded.TryAdd(name, asm))
            throw new Exception($"lib assembly '{name}' is already loaded");
    }

    public static bool TryGet(string name, [MaybeNullWhen(false)] out Assembly asm)
    {
        return Loaded.TryGetValue(name, out asm);
    }

    // 清空登记表和 ALC 列表, 给测试恢复进程状态用
    internal static void Clear()
    {
        Loaded.Clear();
        Groups.Clear();
    }
}
