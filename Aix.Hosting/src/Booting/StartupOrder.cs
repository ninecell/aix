using Aix.Service;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 补齐编排清单中的服务依赖，并按累计权重确定启动顺序。
internal static class StartupOrder
{
    // 根据本次发现的服务生成新的启动清单，不修改原编排条目。
    // 说明：累计权重越大，启动越早；权重相同时保留发现顺序。
    internal static List<ServiceEntry> Expand(
        IReadOnlyList<ServiceEntry> entries,
        IDictionary<string, ServiceDescriptor> registry)
    {
        var listed = Listed(entries);
        var deps = Deps(listed, registry);
        var dependents = Dependents(deps);
        var acc = Weights(deps, registry, listed, dependents);

        // 依赖表只添加不删除，稳定排序能让同权重的服务保持发现顺序。
        return
        [
            .. deps.Keys
                .OrderByDescending(kind => acc[kind])
                .Select(kind => new ServiceEntry(kind)
                {
                    Depends = deps[kind], Weight = acc[kind], Amount = registry[kind].Amount
                })
        ];
    }

    // 将启动顺序、累计权重、实例数和依赖排成一张日志表。
    // 注意：请传入 Expand 返回的清单，原始编排条目可能缺少这些信息。
    internal static string Table(List<ServiceEntry> order)
    {
        var heads = new[] { "#", "Kind", "Weight", "Amount", "Depends" };
        var rows = new List<string[]>();
        for (var i = 0; i < order.Count; i++)
        {
            var entry = order[i];
            rows.Add(
            [
                (i + 1).ToString(),
                entry.Kind,
                entry.Weight.ToString() ?? "",
                entry.Amount.ToString() ?? "",
                string.Join(", ", entry.Depends ?? [])
            ]);
        }

        return Table(heads, rows);
    }

    // 将表头和数据行排成按列对齐的文本表格。
    internal static string Table(string[] heads, IReadOnlyList<string[]> rows)
    {
        var widths = new int[heads.Length];
        for (var c = 0; c < heads.Length; c++)
            widths[c] = Math.Max(heads[c].Length, rows.Count == 0 ? 0 : rows.Max(r => r[c].Length));

        var lines = new List<string>
        {
            string.Join(" ", heads.Select((h, c) => h.PadRight(widths[c]))),
            string.Join(" ", widths.Select(w => new string('-', w)))
        };
        lines.AddRange(rows.Select(row =>
            string.Join(" ", row.Select((v, c) => v.PadRight(widths[c])))));
        return string.Join("\n", lines);
    }

    // 按服务种类整理编排条目，清单为空或种类重复时抛出异常。
    private static Dictionary<string, ServiceEntry> Listed(IReadOnlyList<ServiceEntry> entries)
    {
        if (entries.Count == 0)
            throw new Exception("orchestration is empty: list at least one service");

        var listed = new Dictionary<string, ServiceEntry>();
        foreach (var entry in entries)
            if (!listed.TryAdd(entry.Kind, entry))
                throw new Exception($"kind listed twice in the orchestration: {entry.Kind}");
        return listed;
    }

    // 找出每种服务实际使用的依赖，并补齐清单中未列出的服务。
    // 说明：条目指定的依赖会替换服务声明中的依赖，空数组表示取消所有依赖。
    // 注意：服务必须已登记，且只能依赖单例服务。
    private static Dictionary<string, string[]> Deps(
        Dictionary<string, ServiceEntry> listed,
        IDictionary<string, ServiceDescriptor> registry)
    {
        var deps = new Dictionary<string, string[]>();
        var queue = new Queue<(string Kind, string By)>();
        foreach (var kind in listed.Keys) queue.Enqueue((kind, "orchestration"));

        while (queue.Count > 0)
        {
            var (kind, by) = queue.Dequeue();
            if (deps.ContainsKey(kind)) continue;

            // 仅作为依赖加载的业务程序集不会自动登记其中的服务，必须在节点清单中列出。
            if (!registry.TryGetValue(kind, out var meta))
                throw new Exception(
                    $"service kind not registered: {kind} (referenced by {by}), " +
                    $"fix the orchestration or the [Service] kinds, or list the assembly that defines '{kind}' in the manifest");

            var depends = listed.TryGetValue(kind, out var entry) && entry.Depends is not null
                ? entry.Depends
                : meta.Depends;

            // 同一依赖写两次会让该服务的权重被重复计入。
            if (depends.Length != depends.Distinct().Count())
                throw new Exception($"service {kind} has duplicate dependencies: {string.Join(", ", depends)}");

            foreach (var dep in depends)
            {
                if (!registry.TryGetValue(dep, out var depMeta))
                    throw new Exception(
                        $"service {kind} depends on {dep}, which is not registered: " +
                        $"fix the dependency list, or list the assembly that defines '{dep}' in the manifest");
                if (!depMeta.IsSingleton())
                    throw new Exception(
                        $"service {kind} depends on {dep}, which is not a singleton: [Service(Depends)] only supports singletons");
                queue.Enqueue((dep, kind));
            }

            deps[kind] = depends;
        }

        return deps;
    }

    // 列出直接依赖每种服务的其他服务。
    private static Dictionary<string, List<string>> Dependents(Dictionary<string, string[]> deps)
    {
        var dependents = deps.Keys.ToDictionary(kind => kind, _ => new List<string>());
        foreach (var (kind, ds) in deps)
        foreach (var dep in ds)
            dependents[dep].Add(kind);
        return dependents;
    }

    // 计算每种服务的累计权重，发现循环依赖时抛出异常。
    // 说明：累计权重等于自身权重加上所有直接依赖它的服务的累计权重。
    // 说明：自身权重优先取编排条目中的值，未指定时使用服务声明值。
    private static Dictionary<string, long> Weights(
        Dictionary<string, string[]> deps,
        IDictionary<string, ServiceDescriptor> registry,
        Dictionary<string, ServiceEntry> listed,
        Dictionary<string, List<string>> dependents)
    {
        var acc = new Dictionary<string, long>();
        var onPath = new List<string>();

        long Acc(string kind)
        {
            // 计算权重时沿依赖的反方向递归，报错时要反转路径才能显示实际依赖关系。
            if (onPath.Contains(kind))
            {
                var cycle = onPath.Skip(onPath.IndexOf(kind)).Reverse().ToList();
                cycle.Insert(0, cycle[^1]);
                throw new Exception($"dependency cycle: {string.Join(" -> ", cycle)}");
            }

            if (acc.TryGetValue(kind, out var total)) return total;

            var declared = registry[kind].Weight;
            var seed = listed.TryGetValue(kind, out var entry) && entry.Weight is { } w
                ? w
                : declared;
            // 自身权重必须为正，才能保证服务比所有依赖它的服务先启动。
            if (seed < 1)
                throw new Exception(
                    $"service {kind} has {(seed == declared ? "declared" : "entry")} weight {seed}: weight must be at least 1");

            onPath.Add(kind);
            total = seed;
            foreach (var dependent in dependents[kind]) total += Acc(dependent);
            onPath.RemoveAt(onPath.Count - 1);
            acc[kind] = total;
            return total;
        }

        foreach (var kind in deps.Keys) Acc(kind);
        return acc;
    }
}
