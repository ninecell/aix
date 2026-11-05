using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 把编排清单展开成启动顺序:
//   1. 条目级 Depends 非空时,替换该服务 [Service(Depends)] 里声明的依赖(极少用)
//   2. 沿 [Service(Depends)] 把没列出来的依赖也拉进闭包
//   3. 拓扑排序,依赖在前;成环当场报
//   4. 同一批就绪的里面,权重小的先起(条目级 Weight 覆盖 [Service(Weight)] 的声明);
//      权重只是微调,不破依赖:依赖别人的,再小也得等
// 纯函数:登记表以字典快照传入,不依赖全局状态,方便测试
internal static class StartupOrder
{
    internal static List<ServiceEntry> Expand(
        IReadOnlyList<ServiceEntry> entries,
        IReadOnlyDictionary<string, (string[] Depends, bool Singleton, int Weight)> registry)
    {
        // 空清单 = 编排器写漏了(忘了链下去/只 return new()),起了个 0 服务的假节点,当场报
        if (entries.Count == 0)
            throw new Exception("orchestration is empty: list at least one service");

        // 显式条目表:同一 kind 列两次 = 清单写重了,当场报
        var listed = new Dictionary<string, ServiceEntry>();
        foreach (var entry in entries)
            if (!listed.TryAdd(entry.Kind, entry))
                throw new Exception($"kind listed twice in the orchestration: {entry.Kind}");

        // 闭包展开。deps: kind -> 它的依赖
        // (显式条目带条目级 Depends 时,替换登记表里 [Service(Depends)] 的声明)
        var deps = new Dictionary<string, string[]>();
        var queue = new Queue<(string Kind, string By)>();
        foreach (var entry in entries) queue.Enqueue((entry.Kind, "orchestration"));

        while (queue.Count > 0)
        {
            var (kind, by) = queue.Dequeue();
            if (deps.ContainsKey(kind)) continue;

            if (!registry.TryGetValue(kind, out var meta))
                throw new Exception(
                    $"service kind not registered: {kind} (referenced by {by}), fix the orchestration or the [Service] kinds");

            var depends = listed.TryGetValue(kind, out var entry) && entry.Depends is not null
                ? entry.Depends
                : meta.Depends;

            foreach (var dep in depends)
            {
                if (!registry.TryGetValue(dep, out var depMeta))
                    throw new Exception($"service {kind} depends on {dep}, which is not registered");
                if (!depMeta.Singleton)
                    throw new Exception(
                        $"service {kind} depends on {dep}, which is not a singleton: [Service(Depends)] only supports singletons");
                queue.Enqueue((dep, kind));
            }

            deps[kind] = depends;
        }

        // 拓扑排序(Kahn):一个结点的依赖全排出去后它才就绪
        // 有效权重:条目写了用条目的,没写用 [Service(Weight)] 的声明值
        // index 是发现序,只作同权重时的稳定先后
        var weight = new Dictionary<string, int>();
        var index = new Dictionary<string, int>();
        var seen = 0;
        foreach (var kind in deps.Keys)
        {
            weight[kind] = listed.TryGetValue(kind, out var entry) && entry.Weight is int w ? w : registry[kind].Weight;
            index[kind] = seen++;
        }

        var wait = deps.ToDictionary(kv => kv.Key, kv => kv.Value.Length);
        var dependents = deps.Keys.ToDictionary(kind => kind, _ => new List<string>());
        foreach (var (kind, ds) in deps)
            foreach (var dep in ds)
                dependents[dep].Add(kind);

        var ready = new List<string>(deps.Where(kv => kv.Value.Length == 0).Select(kv => kv.Key));
        var order = new List<string>();
        while (ready.Count > 0)
        {
            // 就绪的里面挑(权重, 发现序)最小的:依赖是硬约束,权重只决定"都就绪时谁先"
            var kind = ready.OrderBy(k => weight[k]).ThenBy(k => index[k]).First();
            ready.Remove(kind);
            order.Add(kind);
            foreach (var dependent in dependents[kind])
                if (--wait[dependent] == 0)
                    ready.Add(dependent);
        }

        if (order.Count != deps.Count)
            throw new Exception($"dependency cycle: {Cycle(deps, order)}");

        // 排序结果是 kind 序列;闭包拉起来的条目没有条目级补充,显式条目带上自己的(依赖/权重)
        return order.Select(kind => listed.GetValueOrDefault(kind) ?? new ServiceEntry(kind)).ToList();
    }

    // 从没排出去的结点沿依赖走,走回走过的点就是环,拼出 "A -> B -> A" 这样的路径
    private static string Cycle(Dictionary<string, string[]> deps, List<string> order)
    {
        var stuck = deps.Keys.Where(kind => !order.Contains(kind)).ToList();
        var seen = new List<string>();
        var current = stuck[0];
        while (!seen.Contains(current))
        {
            seen.Add(current);
            current = deps[current].First(dep => !order.Contains(dep));
        }

        var cycle = seen.Skip(seen.IndexOf(current)).ToList();
        cycle.Add(current);
        return string.Join(" -> ", cycle);
    }
}
