namespace Aix.Alc;

// 记录两份集合之间的文件变化和可能受影响的程序集名称，不保留旧映像。
internal sealed class AssemblyChanges
{
    internal IReadOnlyList<string> Added { get; }
    internal IReadOnlyList<string> Modified { get; }
    internal IReadOnlyList<string> Removed { get; }
    // 只有部署路径改变、文件内容完全相同的程序集。
    internal IReadOnlyList<string> Relocated { get; }
    // 包括变动本身和新旧两版的递归上行依赖，不包含单纯的路径变化。
    internal IReadOnlySet<string> Affected { get; }

    internal AssemblyChanges(Assemblies previous, Assemblies next)
    {
        var added = new List<string>();
        var modified = new List<string>();
        var relocated = new List<string>();
        foreach (var image in next)
        {
            var name = image.Identity.Name;
            var old = previous.Get(name);
            if (ReferenceEquals(old, image)) continue;
            if (old is null) added.Add(name);
            else if (!old.SameContent(image)) modified.Add(name);
            else if (!Assemblies.PathsComparer.Equals(old.Dll, image.Dll)) relocated.Add(name);
        }

        var removed = previous.Select(image => image.Identity.Name).Where(name => next.Get(name) is null).ToList();
        Added = added.AsReadOnly();
        Modified = modified.AsReadOnly();
        Removed = removed.AsReadOnly();
        Relocated = relocated.AsReadOnly();
        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Include(previous, removed, modified, affected);
        Include(next, added, modified, affected);
        Affected = affected.AsReadOnly();
    }

    // 删除项只在旧集合中查找，新增项只在新集合中查找。两边都要考虑被替换的文件。
    private static void Include(Assemblies assemblies, List<string> unique, List<string> modified, HashSet<string> affected)
    {
        if (unique.Count == 0 && modified.Count == 0) return;
        var roots = unique.Concat(modified);
        affected.UnionWith(roots);
        foreach (var image in assemblies.Dependents(roots, recursive: true)) affected.Add(image.Identity.Name);
    }
}
