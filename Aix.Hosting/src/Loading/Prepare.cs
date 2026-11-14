namespace Aix.Hosting.Loading;

// assembly loading prepare phase

public static class Prepare
{
    // 备好待装的分组, libs 和 apps 共用三步:
    // 路径必须是全路径 -> 按引用依赖分组 -> 名字已被默认 ALC 一侧占用的报错
    internal static List<List<DependencyGroups.Item>> Build(IReadOnlyList<string> files)
    {
        var full = files.Select(FullPath).ToList();
        var groups = DependencyGroups.Build(full);
        DefaultAssemblies.Reject(groups.SelectMany(g => g));
        return groups;
    }


    // manifest 里的 assemblies 必须是全路径
    private static string FullPath(string entry)
    {
        return !Path.IsPathFullyQualified(entry)
            ? throw new Exception($"manifest assembly path is not absolute: '{entry}'")
            : Path.GetFullPath(entry);
    }
}
