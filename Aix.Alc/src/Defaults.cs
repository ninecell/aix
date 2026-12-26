using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 默认 ALC 一侧的程序集名单
internal static class Defaults
{
    private static readonly Lock Gate = new();
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    private static readonly AssemblyLoadContext Alc = AssemblyLoadContext.Default;

    // TPA 清单里的文件(统一成全路径)
    private static readonly List<string> FrameworkFiles = [];

    // TPA 清单按程序集名(文件名去掉 .dll)索引, 随 FrameworkFiles 一起建
    private static readonly Dictionary<string, string> FrameworkFileByName = new(NoCase);


    // 使用默认 ALC 加载程序集, 路径交出去之后 Default 自己有三条规矩(实测):
    // 名字在 TPA 里的装 TPA 那份, 给的路径形同虚设、MVID 也不核; 但给的文件版本比 TPA 那份高时装不了, 抛 FileLoadException;
    // 名字不在 TPA 但已装进 Default 的, 返回已装那份, MVID 不同直接抛 FileLoadException;
    // 全新的名字才真按路径装。所以只把归 Default 的那个文件本身交给它(见 Taken), 拿回来的就是这个文件。
    // 不用读进内存的方式: 清单里的名字只认清单文件, 给它流也不会用
    internal static Assembly LoadAssembly(string file)
    {
        return Alc.LoadFromAssemblyPath(file);
    }

    // 仅复用默认环境已经拥有或由启动器指定的文件，不按简单名认领别处的同名文件。
    public static Assembly? TryLoad(string file)
    {
        var path = Path.GetFullPath(file);
        return Taken(path) ? LoadAssembly(path) : null;
    }

    // 检查某个程序集文件是否由默认 ALC 管理。
    // 两侧都统一成全路径再比: 宿主给的路径(Location/TPA)保留启动时的写法(短路径、正斜杠都原样),
    // 扫描出来的路径是 GetFullPath 过的(短名展开成长名、斜杠统一)
    internal static bool Taken(string file)
    {
        return Files().Contains(Path.GetFullPath(file));
    }

    // 名字在 TPA 清单里: 运行时按名字解析一律落到 TPA 那份(Default 管), 别处同名的文件永远轮不到, 这个名字归 Default。
    // TPA 按文件名(去掉 .dll)认名字, 与运行时按名字查 TPA 同一口径
    internal static bool IsFrameworkName(string name)
    {
        var yes = FrameworkFile(name) is not null;
        return yes;
    }

    // 名字在 TPA 清单里时, TPA 里的那个文件(统一成全路径); 不在给 null
    internal static string? FrameworkFile(string name)
    {
        FrameworkAssemblies();
        return FrameworkFileByName.GetValueOrDefault(name);
    }

    // 归默认 ALC 的所有程序集文件: 已装进 Default 的 + TPA 清单里的(还没装的也算), 都统一成全路径。
    // 动态生成的、从内存装入的没有文件(Location 为空串), 不算
    private static HashSet<string> Files()
    {
        var loaded = Alc.Assemblies
            .Where(a => !a.IsDynamic && a.Location.Length > 0)
            .Select(a => Path.GetFullPath(a.Location));
        return loaded.Concat(FrameworkAssemblies()).ToHashSet(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }


    public static IEnumerable<string> FrameworkAssemblies()
    {
        lock (Gate)
        {
            if (FrameworkFiles.Count > 0) return FrameworkFiles;

            var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            if (tpa is not string { Length: > 0 } list)
                throw new Exception("'TRUSTED_PLATFORM_ASSEMBLIES' is not available");
            // 启动器按平台的路径分隔符拼清单: Windows 分号, Linux/macOS 冒号。
            // 清单里是启动时的写法(经短路径启动就是短路径), 统一成全路径再存
            const StringSplitOptions options = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            FrameworkFiles.AddRange(list.Split(Path.PathSeparator, options).Select(Path.GetFullPath).Distinct());
            foreach (var file in FrameworkFiles)
                FrameworkFileByName.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            return FrameworkFiles;
        }
    }
}
