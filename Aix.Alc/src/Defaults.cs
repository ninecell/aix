using System.Reflection;
using System.Runtime.InteropServices;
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

    // 名字是否被默认 ALC 一侧占用, 装载对账(Audit)用
    internal static bool Taken(string name)
    {
        return Names().Contains(name);
    }

    // 默认 ALC 一侧的全体名字
    private static HashSet<string> Names()
    {
        // 来源一: 已经装进默认 ALC 的, 兜住运行期动态装载的漏网
        var names = Alc.Assemblies
            // AssemblyName.Name 对已装程序集不会为空
            .Select(a => a.GetName().Name!)
            .ToHashSet(NoCase);

        lock (Gate)
        {
            if (FrameworkDllNames.Count == 0)
                foreach (var file in FrameworkDlls())
                    FrameworkDllNames.Add(Path.GetFileNameWithoutExtension(file));

            // 往 NoCase 集合里并, 比较器跟着 names 走——[..a, ..b] 新建的集合用默认
            // 比较器, 大小写就分家了(实测 Taken("system.runtime") 曾为 false)
            names.UnionWith(FrameworkDllNames);
            return names;
        }
    }


    // .NET 框架侧的解析清单:优先用 TPA——进程启动时 .NET 启动器按 runtimeconfig + deps.json
    // 算好的"本进程实际要用的框架文件"清单(挂 FrameworkReference 后 ASP.NET 框架件全在
    // 里面,实测 316 件)。装在哪、装了几个版本、DOTNET_ROOT 指到哪,启动器都已算好,
    // 比自己扫目录猜布局可靠。先问 TPA 再动目录: 共享框架目录全扫一遍 5~12ms, 名册每条
    // 命令都要过一遍, 拿得到 TPA 却先扫目录就是白付(实测)。TPA 拿不到的宿主退回扫目录
    public static IEnumerable<string> FrameworkDlls()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (tpa is string tpas)
        {
            // 启动器按平台的路径分隔符拼这张清单: Windows 上是分号, Linux/macOS 上是冒号
            var files = tpas.Split(Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (files.Length != 0) return files;
        }

        // .NET runtime 的 dll
        // 如 C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.11
        // 包含 System.Runtime、System.Console、System.Linq…… 整个基础运行时面，无 ASP.NET、无第三方
        // 使用 dotnet --list-runtimes 可以查看所有 runtime 列表
        // 但具体某个进程启动时只会使用一个 runtime 版本
        var runtime = Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll");

        // .NET 运行时 shared 目录下所有框架
        // (指官方的“共享框架”（shared framework）, 就是上面 runtimeconfig.json 里 framework.name 那个东西：
        //  由 dotnet 安装器装到机器全局、有官方名字、有自己独立版本线的一整套程序集)
        // 如: Microsoft.AspNetCore.App, Microsoft.NETCore.App
        // 版本倒序排，撞名时先进池先见者留（新版本赢）
        var shared = SharedFrameworkDirs()
            .SelectMany(d => Directory.GetFiles(d, "*.dll"));

        return UniqueByName(runtime.Concat(shared));
    }


    private static List<string> UniqueByName(IEnumerable<string> files)
    {
        return [.. files.DistinctBy(Path.GetFileNameWithoutExtension, NoCase)];
    }

    // TPA 拿不到时的退路:收集机器上全部共享框架目录。GetRuntimeDirectory() 形如
    // <dotnet 根>/shared/Microsoft.NETCore.App/<版本>/,同级还住着 Microsoft.AspNetCore.App
    // 等别的框架(各自可有多个版本);版本倒序,同名 dll 新版本先进池先见者留。
    // 布局不标准就当没有:顶多少喂别的框架的件,NETCore.App 自己那份由 Scan 单独喂着
    private static IEnumerable<string> SharedFrameworkDirs()
    {
        // GetRuntimeDirectory() 与 BaseDirectory 都带尾分隔符(实测),比较前先归一化;
        // TrimEnd 同时保证下面的两级上溯不吃亏(带尾分隔符时 GetDirectoryName 会剥浅一层)
        var runtime = RuntimeEnvironment.GetRuntimeDirectory()
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var app = AppContext.BaseDirectory
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // 自包含/单文件部署:运行时就住在 app 目录里,机器上没有共享框架目录可扫。
        // 判据用"运行时目录是否就是 app 目录"这个部署性质,不认目录名——
        // 框架名(Microsoft.NETCore.App)是产品偶发事实,布局才是本质
        if (string.Equals(runtime, app, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal))
            yield break;

        // 框架依赖部署:运行时目录形如 <dotnet 根>/shared/<框架名>/<版本>/,
        // 再上两级就是 shared 根,里面住着各框架(AspNetCore 等)的各版本
        var shared = Path.GetDirectoryName(Path.GetDirectoryName(runtime));
        if (shared is null) yield break;

        var dirs = new List<(Version Ver, string Path)>();
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var framework in Directory.EnumerateDirectories(shared, "*", options))
        foreach (var version in Directory.EnumerateDirectories(framework, "*", options))
            if (Version.TryParse(Path.GetFileName(version), out var ver))
                dirs.Add((ver, version));

        dirs.Sort((a, b) => b.Ver.CompareTo(a.Ver));
        foreach (var (_, path) in dirs)
            yield return path;
    }
}
