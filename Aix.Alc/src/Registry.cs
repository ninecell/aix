using System.Reflection;
using System.Runtime.InteropServices;

namespace Aix.Alc;

// 进程级名册: name -> 现役程序集。每个 dll 住自己的可卸载 ALC, 解析依赖走创建时的名册快照
// manifest 分 [libs]/[apps] 只是清单组织, 装载侧一视同仁: 谁都能热更, 都走同一套上行依赖换版
// 热更的换版单位 = 被换 dll 的上行依赖(所有直接间接引用它的), 见 Upgrade
// 写路径: Load 不加锁, 调用方保证串行; Require 自己加锁, 并发调用进得来
public static partial class Registry
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // Require 装载段的锁: 名册是进程级, 并发调用在这里排成一路
    private static readonly Lock Gate = new();

    // 正在运行中的程序集
    private static Dictionary<string, AssemblyInfo> _running = new(NoCase);

    // 根据程序集名称(非文件名) 获取 AssemblyInfo 实例
    public static bool TryGet(string name, out AssemblyInfo? assembly)
    {
        if (_running.TryGetValue(name, out var e))
        {
            assembly = e;
            return true;
        }

        assembly = null;
        return false;
    }

    // 名册上全部现役程序集, 发现 [Service] 扫全量用
    public static List<Assembly> Assemblies()
    {
        return [.. _running.Values.Select(r => r.Assembly).Distinct()];
    }

    // 清空名册与候选, 测试隔离用(清完可重新 Setup/Load; 已建 ALC 不主动卸, 丢给 GC 收)
    // 进 Gate 清: Require 装载段持有同一把锁, 不然它换新字典时会把清掉的条目从快照里带回来
    internal static void Clear()
    {
        lock (Gate)
        {
            _running = new Dictionary<string, AssemblyInfo>(NoCase);
            AssemblyMetas.Clear();
            Unmanaged.Clear();
        }
    }


    // .NET 框架侧的解析清单:优先用 TPA——进程启动时 .NET 启动器算好的"本进程实际要用的
    // 框架文件"清单(挂 FrameworkReference 后 ASP.NET 框架件全在里面,实测 316 件)。
    // 装在哪、装了几个版本、DOTNET_ROOT 指到哪,启动器都已按 runtimeconfig 算好,
    // 比自己扫目录猜布局可靠。TPA 拿不到的宿主退回扫目录的老办法
    public static IEnumerable<string> DotnetFrameworkDlls()
    {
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
        var shared = SharedFrameworkDirs().SelectMany(d => Directory.GetFiles(d, "*.dll"));
        var framework = runtime.Concat(shared);

        var result = UniqueByName(framework);

        // TPA: TRUSTED_PLATFORM_ASSEMBLIES
        // 是 .NET 启动器在进程启动时按 runtimeconfig + deps.json 算好的“本进程实际要用的全部框架文件”清单。
        // 优先用它，是因为机器装了哪些框架、装了几个版本、DOTNET_ROOT 指到哪，启动器都已经替你算过一遍，
        // 比自己扫目录猜布局可靠。
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (tpa is not string tpas) return result;

        var files = tpas.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return files.Length > 0 ? files : result;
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
