namespace Aix.Utils;

// 路径相关工具模块

public static class Paths
{
    public static string? Parent(string? dir)
    {
        return Dirs.Parent(dir);
    }
}
