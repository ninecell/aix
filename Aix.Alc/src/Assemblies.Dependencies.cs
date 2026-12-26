namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 返回这个程序集直接引用的程序集。recursive 为 true 时，继续查找它们的下行依赖。
    public IReadOnlyList<Metadata> Dependencies(string name, bool recursive = false)
    {
        return Traverse(Find(name), DirectDependencies, recursive);
    }

    // 返回直接引用这个程序集的其他程序集。recursive 为 true 时，继续查找上行依赖。
    public IReadOnlyList<Metadata> Dependents(string name, bool recursive = false)
    {
        var root = Find(name);
        var users = this.SelectMany(source => source.Refs, (source, reference) => (Source: source, reference.Name))
            .ToLookup(pair => pair.Name, pair => pair.Source, NameComparer);
        return Traverse(root, item => users[item.Identity.Name], recursive);
    }

    // 只查询集合内的引用关系。平台程序集由运行时提供，缺少的私有依赖在创建环境时报告。
    private IEnumerable<Metadata> DirectDependencies(Metadata source)
    {
        foreach (var reference in source.Refs)
            if (Get(reference.Name) is { } target)
                yield return target;
    }

    // 同一个程序集只返回一次。即使有循环引用，也不把查询起点算进结果。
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
