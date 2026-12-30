namespace Aix.Utils;

// 查找路径的上一级目录，或校验并规范化绝对路径。

public static class Paths
{
    // 从路径字符串中提取父目录，不访问文件系统。
    // 注意：根目录返回 null，只有文件名时返回空字符串，传入 null 会抛出异常。
    public static string? Parent(string? dir)
    {
        return Dirs.Parent(dir);
    }

    // 校验并规范化绝对路径，防止同一路径在不同工作目录下指向不同文件。
    // 注意：相对路径会被拒绝，不会自动补全；不检查文件是否存在。
    public static string Absolute(string file)
    {
        return !Path.IsPathFullyQualified(file)
            ? throw new Exception($"path is not absolute: '{file}'")
            : Path.GetFullPath(file);
    }
}
