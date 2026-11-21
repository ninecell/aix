using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 默认 ALC 一侧的程序集名单: 已经装进去的 + 部署清单解析出来的 + aix 所在目录扫出来的
// 这些名字不许再进热更 ALC: 同名装两份, 同一个类型会变成两套, 跨界传参直接炸
internal static class Defaults
{
    private static readonly AssemblyLoadContext DefaultAlc = AssemblyLoadContext.Default;

    // 检查待加载的程序集，确保里面不会出现已经被 Default ALC 加载过的程序集
    public static void Reject(IEnumerable<Meta> items)
    {
        var taken = Names();
        foreach (var item in items)
            if (taken.Contains(item.Name))
                throw new Exception(
                    $"assembly '{item.Name}' ({item.File}) is already taken by the default AssemblyLoadContext, remove it from the manifest");
    }

    // 使用默认 ALC 加载程序集
    public static Assembly LoadAssembly(string file)
    {
        return DefaultAlc.LoadFromAssemblyPath(file);
    }

    // 名字是否被默认 ALC 一侧占用, 装载对账(Audit)用
    internal static bool Taken(string name)
    {
        return Names().Contains(name);
    }

    // 默认 ALC 一侧的全体名字, 三个来源并起来(宁可多报: 只要名字撞上就挡)
    private static HashSet<string> Names()
    {
        // 来源一: 已经装进默认 ALC 的, 兜住运行期动态装载的漏网
        var names = AssemblyLoadContext.Default.Assemblies
            // AssemblyName.Name 对已装程序集不会为空
            .Select(a => a.GetName().Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 来源二(主力): TPA(Trusted Platform Assemblies) = 这个进程的部署清单, host 启动时照
        // deps.json 解析出的全体(自己 + 全部依赖 + 框架件, 含第三方包)。默认 ALC 按名解析就查这张单子;
        // deps.json 不在场时 host 退化为把 aix 所在目录整个并进 TPA, 那时来源三就冗余了(无害);
        // 框架件大多是首次用到才装, 只查来源一的快照会漏(比如 System.Text.Json)
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            foreach (var file in tpa.Split(';'))
            {
                if (file.Length == 0) continue;
                names.Add(Path.GetFileNameWithoutExtension(file));
            }

        // 来源三: aix 所在目录第一层的 dll, 不递归——libs/、apps/ 子目录里的件不归它管
        // deps.json 在场时 TPA 只含依赖图上的件, 目录里多出来的野 dll 它看不见;
        // 名单名字跟野 dll 撞上 = 同一个件部署到了两处, 该报
        // Windows 下 *.dll 会捎带匹配 .dllx 这类长扩展名, 得再核一遍扩展名, 不然会误拒
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
            if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                names.Add(Path.GetFileNameWithoutExtension(file));

        return names;
    }
}
