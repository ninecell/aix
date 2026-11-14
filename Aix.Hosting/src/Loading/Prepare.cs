namespace Aix.Hosting.Loading;

// assembly loading prepare phase

public static class Prepare
{
    // 备好待装的清单, libs 和 apps 共用三步:
    // 路径必须是全路径 -> 依赖表(读引用 + 拓扑排序) -> 名字已被默认 ALC 一侧占用的报错
    internal static List<AssemblyInfo> Build(IReadOnlyList<string> files)
    {
        var infos = Dependencies.Build(FullPaths(files));
        DefaultAssemblies.Reject(infos);
        return infos;
    }

    // manifest 里的程序集路径必须是全路径; 热更(Upgrade)的文件同一条规矩
    internal static List<string> FullPaths(IReadOnlyList<string> files) =>
        [.. files.Select(FullPath)];

    private static string FullPath(string entry)
    {
        return !Path.IsPathFullyQualified(entry)
            ? throw new Exception($"manifest assembly path is not absolute: '{entry}'")
            : Path.GetFullPath(entry);
    }
}
