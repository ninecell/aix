namespace Aix.Utils;

// 路径相关工具模块

public static class Paths
{
    public static string? Parent(string? dir)
    {
        return Dirs.Parent(dir);
    }

    public static string Absolute(string file)
    {
        return !Path.IsPathFullyQualified(file)
            ? throw new Exception($"path is not absolute: '{file}'")
            : Path.GetFullPath(file);
    }
}
