namespace Aix.Alc;

// assembly dependency resolver

internal static class Dependency
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 下行依赖展开: 从 root 出发沿引用表把走得到的都收进来, 拓扑排好(被依赖的在前)。
    // metas: 当前已解析到的所有 meta 清单
    internal static List<Metadata> Expand(Metadata root, IReadOnlyDictionary<string, Metadata> metas)
    {
        var index = new Dictionary<string, Metadata>(NoCase);
        foreach (var meta in metas.Values) index.TryAdd(meta.Name, meta);

        // root 自己的名字以 root 文件为准: 要装的就是这一份, 池子先见者是谁都盖不过它
        index[root.Name] = root;

        // 从 root 沿引用表收可达集
        var reach = new Dictionary<string, Metadata>(NoCase);
        var queue = new Queue<Metadata>([root]);
        while (queue.Count > 0)
            foreach (var name in queue.Dequeue().Refs)
                if (index.TryGetValue(name, out var meta) && reach.TryAdd(meta.Name, meta))
                    queue.Enqueue(meta);

        return Sort([.. reach.Values]);
    }

    // 拓扑排序(被依赖的在前): 一轮轮挑"名单内依赖都已就位"的成员, 挑不动 = 有环
    // 名单外的引用算环境件(默认 ALC/TPA 那侧), 不参与排序。
    // C# 工具链正常产不出互相引用的程序集(编译期元数据依赖天然无环), 报环防的是异常产物。
    // 每轮全量扫一遍(O(n^2)): 名单就几十个 dll 且只在装载时跑一次, 不值得上队列那套
    private static List<Metadata> Sort(List<Metadata> metas)
    {
        var inList = metas.Select(i => i.Name).ToHashSet(NoCase);

        var placed = new HashSet<string>(NoCase);
        var ordered = new List<Metadata>(metas.Count);
        while (ordered.Count < metas.Count)
        {
            // 就绪 = 自己没就位过, 且名单内引用全都就位了(名单外的不管)
            var ready = metas
                .Where(i => !placed.Contains(i.Name)
                            && i.Refs.All(r => !inList.Contains(r) || placed.Contains(r)))
                .ToList();
            if (ready.Count == 0)
                throw new Exception($"circular dependency among: {string.Join(", ",
                    metas.Where(i => !placed.Contains(i.Name)).Select(i => i.Name))}");

            foreach (var info in ready)
            {
                ordered.Add(info);
                placed.Add(info.Name);
            }
        }

        return ordered;
    }
}
