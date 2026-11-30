using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 默认 ALC 一侧的程序集名单
public static class Defaults
{
    private static readonly Lock Gate = new();
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    private static readonly AssemblyLoadContext Alc = AssemblyLoadContext.Default;
    private static readonly List<string> FrameworkDllNames = [];


    // 使用默认 ALC 加载程序集, 路径交出去之后 Default 自己有三条规矩(实测):
    // 名字在 TPA 里的一律装 TPA 那份, 给的路径形同虚设、MVID 也不核
    //  (Registry 目前不核对: 名字被 TPA 那份顶掉时不报错, 拿到的就是 TPA 那份);
    // 名字不在 TPA 但已装进 Default 的, 返回已装那份, MVID 不同直接抛 FileLoadException;
    // 全新的名字才真按路径装。不用读进内存的方式: 清单里的名字只认清单文件, 给它流也不会用
    public static Assembly LoadAssembly(string file)
    {
        return Alc.LoadFromAssemblyPath(file);
    }

    // 检查某个程序集文件是否由默认 ALC 管理
    internal static bool Taken(string file)
    {
        return Files().Contains(file);
    }

    // 已由 Default ALC 加载的所有程序集文件
    private static HashSet<string> Files()
    {
        var loaded = Alc.Assemblies.Select(a => a.Location);
        return loaded.Concat(FrameworkAssemblies()).ToHashSet(NoCase);
    }


    public static IEnumerable<string> FrameworkAssemblies()
    {
        lock (Gate)
        {
            if (FrameworkDllNames.Count > 0) return FrameworkDllNames;

            var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            if (tpa is not string { Length: > 0 } list)
                throw new Exception("'TRUSTED_PLATFORM_ASSEMBLIES' is not available");
            // 启动器按平台的路径分隔符拼清单: Windows 分号, Linux/macOS 冒号
            const StringSplitOptions options = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            FrameworkDllNames.AddRange(list.Split(Path.PathSeparator, options).Distinct());
            return FrameworkDllNames;
        }
    }
}
