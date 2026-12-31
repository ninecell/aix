namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 查询指定程序集在本集合中直接依赖的程序集。
    // 说明：recursive 为 true 时也返回间接依赖。
    public IReadOnlyList<AssemblyImage> Dependencies(string name, bool recursive = false)
    {
        return Dependencies([name], recursive);
    }

    // 一次查询多个入口的下行依赖，排除所有起点并去重。
    internal IReadOnlyList<AssemblyImage> Dependencies(IEnumerable<string> names, bool recursive)
    {
        return Traverse(names.Select(Find), DirectDependencies, recursive);
    }

    // 查询本集合中直接依赖指定程序集的其他程序集。
    // 说明：recursive 为 true 时也返回间接依赖它的程序集。
    public IReadOnlyList<AssemblyImage> Dependents(string name, bool recursive = false)
    {
        return Dependents([name], recursive);
    }

    // 同一批上行依赖查询只建立一次反向索引。
    internal IReadOnlyList<AssemblyImage> Dependents(IEnumerable<string> names, bool recursive)
    {
        var roots = names.Select(Find).ToArray();
        if (roots.Length == 0) return [];
        var users = this.SelectMany(source => source.Refs, (source, reference) => (Source: source, reference.Name))
            .ToLookup(pair => pair.Name, pair => pair.Source, NameComparer);
        return Traverse(roots, item => users[item.Identity.Name], recursive);
    }

    // 列出 source 直接引用且能在本集合中找到的程序集。
    private IEnumerable<AssemblyImage> DirectDependencies(AssemblyImage source)
    {
        foreach (var reference in source.Refs)
            if (Get(reference.Name) is { } target)
                yield return target;
    }

    // 沿指定方向查找依赖关系，返回去重后的程序集列表。
    // 说明：即使有循环引用，结果也不包含起点。
    private static List<AssemblyImage> Traverse(IEnumerable<AssemblyImage> roots,
        Func<AssemblyImage, IEnumerable<AssemblyImage>> neighbors,
        bool recursive)
    {
        var seen = new HashSet<AssemblyImage>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<AssemblyImage>();
        foreach (var root in roots)
            if (seen.Add(root)) pending.Enqueue(root);
        var result = new List<AssemblyImage>();
        while (pending.TryDequeue(out var item))
            foreach (var neighbor in neighbors(item))
            {
                if (!seen.Add(neighbor)) continue;
                result.Add(neighbor);
                if (recursive) pending.Enqueue(neighbor);
            }

        return result;
    }
}
