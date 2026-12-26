namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 查询指定程序集在本集合中直接依赖的程序集。
    // 说明：recursive 为 true 时也返回间接依赖。
    public IReadOnlyList<Metadata> Dependencies(string name, bool recursive = false)
    {
        return Traverse(Find(name), DirectDependencies, recursive);
    }

    // 查询本集合中直接依赖指定程序集的其他程序集。
    // 说明：recursive 为 true 时也返回间接依赖它的程序集。
    public IReadOnlyList<Metadata> Dependents(string name, bool recursive = false)
    {
        var root = Find(name);
        var users = this.SelectMany(source => source.Refs, (source, reference) => (Source: source, reference.Name))
            .ToLookup(pair => pair.Name, pair => pair.Source, NameComparer);
        return Traverse(root, item => users[item.Identity.Name], recursive);
    }

    // 列出 source 直接引用且能在本集合中找到的程序集。
    private IEnumerable<Metadata> DirectDependencies(Metadata source)
    {
        foreach (var reference in source.Refs)
            if (Get(reference.Name) is { } target)
                yield return target;
    }

    // 沿指定方向查找依赖关系，返回去重后的程序集列表。
    // 说明：即使有循环引用，结果也不包含起点。
    private static List<Metadata> Traverse(Metadata root, Func<Metadata, IEnumerable<Metadata>> neighbors,
        bool recursive)
    {
        var seen = new HashSet<Metadata>(ReferenceEqualityComparer.Instance) { root };
        var pending = new Queue<Metadata>([root]);
        var result = new List<Metadata>();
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
