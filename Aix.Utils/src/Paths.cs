namespace Aix.Utils;

// 查找路径的上一级目录，或校验并规范化绝对路径。

public static class Paths
{
    // 返回路径的上一级目录；根目录没有上一级，返回 null。
    public static string? Parent(string? dir)
    {
        return Dirs.Parent(dir);
    }

    // 返回规范化的绝对路径；传入相对路径时抛出异常。
    public static string Absolute(string file)
    {
        return !Path.IsPathFullyQualified(file)
            ? throw new Exception($"path is not absolute: '{file}'")
            : Path.GetFullPath(file);
    }
}
