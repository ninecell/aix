namespace Aix.Utils;

public static class Dirs
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions Recurse = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 只看顶层,不往子目录走(recursive 不为 true 时用)
    private static readonly EnumerationOptions NoRecurse = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 路径大小写口径:Windows 不分大小写,其余平台按区分处理(部署在 Linux;macOS 默认不区分,没有专门处理)
    private static readonly bool CaseSensitive = !OperatingSystem.IsWindows();


    public static string? Parent(string? dir)
    {
        return dir is null
            ? throw new Exception("directory name cannot be null")
            : Path.GetDirectoryName(dir);
    }

    // 扫描目录
    public static HashSet<string> Files(string dir, string? extension = "*", bool? recursive = false)
    {
        var comparer = CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var option = recursive == true ? Recurse : NoRecurse;
        extension ??= "*";

        return Directory.GetFiles(dir, extension, option)
            .Select(Path.GetFullPath)
            .ToHashSet(comparer);
    }

    public static HashSet<string> AssemblyFiles(string dir, bool? recursive = false)
    {
        return Files(dir, "*.dll", recursive);
    }

    public static HashSet<string> Directories(string dir, bool? recursive = false)
    {
        var comparer = CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var options = recursive == true ? Recurse : NoRecurse;
        return Directory
            .EnumerateDirectories(dir, "*", options)
            .Select(Path.GetFullPath)
            .ToHashSet(comparer);
    }
}
