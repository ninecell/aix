using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 判断哪些程序集由 .NET 默认装载环境管理，并从该环境加载程序集。
internal static class Defaults
{
    // 保护默认程序集清单和名称索引的初始化。
    private static readonly Lock Gate = new();
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    // 当前进程的默认装载环境。
    private static readonly AssemblyLoadContext Alc = AssemblyLoadContext.Default;

    // .NET 启动器为默认环境指定的程序集路径，包括尚未加载的运行时和应用依赖。
    private static readonly List<string> FrameworkFiles = [];

    // 按不带扩展名的文件名查找启动器指定的程序集路径。
    private static readonly Dictionary<string, string> FrameworkFileByName = new(NoCase);


    // 从默认环境加载指定路径的程序集。
    // 注意：默认环境优先使用启动器指定的文件或已加载的同名程序集，传入路径不保证能换用另一份文件。
    internal static Assembly LoadAssembly(string file)
    {
        return Alc.LoadFromAssemblyPath(file);
    }

    // 尝试从默认环境加载指定程序集。文件不归默认环境管理时返回 null。
    public static Assembly? TryLoad(string file)
    {
        var path = Path.GetFullPath(file);
        return Taken(path) ? LoadAssembly(path) : null;
    }

    // 判断指定文件是否由默认环境管理。
    // 说明：按绝对路径比较，其他目录里的同名文件不算。
    internal static bool Taken(string file)
    {
        return Files().Contains(Path.GetFullPath(file));
    }

    // 判断 .NET 启动器的清单中是否有对应的文件名，不要求程序集已加载。
    internal static bool IsFrameworkName(string name)
    {
        var yes = FrameworkFile(name) is not null;
        return yes;
    }

    // 按不含扩展名的文件名查询 .NET 启动器指定的绝对路径，找不到时返回 null。
    internal static string? FrameworkFile(string name)
    {
        FrameworkAssemblies();
        return FrameworkFileByName.GetValueOrDefault(name);
    }

    // 列出默认环境已经加载的文件和启动器指定的文件。
    // 说明：没有文件路径的动态程序集和内存程序集不在结果中。
    private static HashSet<string> Files()
    {
        var loaded = Alc.Assemblies
            .Where(a => !a.IsDynamic && a.Location.Length > 0)
            .Select(a => Path.GetFullPath(a.Location));
        return loaded.Concat(FrameworkAssemblies()).ToHashSet(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }


    // 获取启动器提供的程序集路径清单，包括运行时和应用依赖。
    public static IEnumerable<string> FrameworkAssemblies()
    {
        lock (Gate)
        {
            if (FrameworkFiles.Count > 0) return FrameworkFiles;

            var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            if (tpa is not string { Length: > 0 } list)
                throw new AlcException("'TRUSTED_PLATFORM_ASSEMBLIES' is not available");
            // 不同平台的路径分隔符不同，路径写法也可能和扫描结果不同。
            const StringSplitOptions options = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            FrameworkFiles.AddRange(list.Split(Path.PathSeparator, options).Select(Path.GetFullPath).Distinct());
            foreach (var file in FrameworkFiles)
                FrameworkFileByName.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            return FrameworkFiles;
        }
    }
}
