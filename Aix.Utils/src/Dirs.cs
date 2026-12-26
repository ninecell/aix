namespace Aix.Utils;

// 查找父目录，或列出目录中的文件和子目录。
public static class Dirs
{
    // 递归查找文件和目录时使用的选项。
    // 说明：包含隐藏项，跳过无权访问的目录，以免中断整个查找。
    private static readonly EnumerationOptions Recurse = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 只查找当前目录下的文件或子目录，同样包含隐藏项并跳过无权访问的项。
    private static readonly EnumerationOptions NoRecurse = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 决定返回的路径集合如何去重：Windows 忽略大小写，其他平台区分大小写。
    private static readonly bool CaseSensitive = !OperatingSystem.IsWindows();


    // 返回路径的上一级目录；根目录没有上一级，返回 null。
    public static string? Parent(string? dir)
    {
        return dir is null
            ? throw new Exception("directory name cannot be null")
            : Path.GetDirectoryName(dir);
    }

    // 返回匹配文件名模式的文件完整路径，默认只查当前目录。
    // 说明：extension 是搜索模式，例如 *.dll。传入 null 时匹配所有文件。
    public static HashSet<string> Files(string dir, string? extension = "*", bool? recursive = false)
    {
        var comparer = CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var option = recursive == true ? Recurse : NoRecurse;
        extension ??= "*";

        return Directory.GetFiles(dir, extension, option)
            .Select(Path.GetFullPath)
            .ToHashSet(comparer);
    }

    // 返回匹配 *.dll 的文件完整路径，默认只查当前目录。
    public static HashSet<string> AssemblyFiles(string dir, bool? recursive = false)
    {
        return Files(dir, "*.dll", recursive);
    }

    // 返回子目录的完整路径，默认只列出直接子目录。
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
