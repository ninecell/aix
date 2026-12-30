namespace Aix.Utils;

// 查找路径的上一级目录，或校验并规范化绝对路径。

public static class Paths
{
    // 返回路径中的父目录部分，不要求路径实际存在。
    // 注意：根目录返回 null，只有文件名时返回空字符串，传入 null 会抛出异常。
    public static string? Parent(string? dir)
    {
        return Dirs.Parent(dir);
    }

    // 返回规范化的绝对路径，不检查文件是否存在。
    // 注意：路径必须完整指定，不能依赖当前目录或当前驱动器，否则抛出异常。
    public static string Absolute(string file)
    {
        return !Path.IsPathFullyQualified(file)
            ? throw new Exception($"path is not absolute: '{file}'")
            : Path.GetFullPath(file);
    }
}
