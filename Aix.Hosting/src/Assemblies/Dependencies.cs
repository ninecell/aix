namespace Aix.Hosting.Assemblies;

// 程序集依赖关系解析模块

internal static class Dependencies
{
    // 从文件中解析程序集的元数据并分析依赖关系
    // 这一步只读取元数据，不会真正做程序集加载
    // 具体的加载会由每个程序集对应的 ALC 来完成，原因如下：
    // 因为 Registry 是由 Default ALC 持有的
    // 如果在 Resolve 的时候，是直接加载 Assembly, 则会导致这些程序集也会被 Default ALC 持有
    // 从而导致热更时无法释放
    internal static List<Meta> Resolve(IReadOnlyList<string> files)
    {
        // 先整个清单读完再查重: 坏文件的报错不被重名挡道
        var metas = files.Select(Meta.Read).ToList();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in metas.Where(info => !names.Add(info.Name)))
            throw new Exception($"duplicate assembly name '{info.Name}', file '{info.File}'");
        return Sort(metas);
    }

    // 拓扑排序(被依赖的在前): 一轮轮挑"名单内依赖都已就位"的成员, 挑不动 = 有环
    // 名单外的引用算环境件(默认 ALC/TPA 那侧), 不参与排序。
    // C# 工具链正常产不出互相引用的程序集(编译期元数据依赖天然无环), 报环防的是异常产物。
    // 每轮全量扫一遍(O(n^2)): 名单就几十个 dll 且只在装载时跑一次, 不值得上队列那套
    private static List<Meta> Sort(List<Meta> metas)
    {
        var noCase = StringComparer.OrdinalIgnoreCase;
        var inList = metas.Select(i => i.Name).ToHashSet(noCase);

        var placed = new HashSet<string>(noCase);
        var ordered = new List<Meta>(metas.Count);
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
