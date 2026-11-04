using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 把编排清单展开成启动顺序:
//   1. 条目级 Depends 非空时,替换该服务 [Service(Depends)] 里声明的依赖(极少用)
//   2. 沿 [Service(Depends)] 把没列出来的依赖也拉进闭包
//   3. 拓扑排序,依赖在前;成环当场报
// 纯函数:登记表以字典快照传入,不依赖全局状态,方便测试
internal static class StartupOrder
{
    internal static List<ServiceEntry> Expand(
        IReadOnlyList<ServiceEntry> entries,
        IReadOnlyDictionary<string, (string[] Depends, bool Singleton)> registry)
    {
        // 空清单 = 编排器写漏了(忘了链下去/只 return new()),起了个 0 服务的假节点,当场报
        if (entries.Count == 0)
            throw new Exception("orchestration is empty: list at least one component or service");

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

        // 拓扑排序(Kahn):一个结点的依赖全排出去后它才就绪;就绪队列按发现顺序出队,顺序确定
        var wait = deps.ToDictionary(kv => kv.Key, kv => kv.Value.Length);
        var dependents = deps.Keys.ToDictionary(kind => kind, _ => new List<string>());
        foreach (var (kind, ds) in deps)
            foreach (var dep in ds)
                dependents[dep].Add(kind);

        var ready = new Queue<string>(deps.Where(kv => kv.Value.Length == 0).Select(kv => kv.Key));
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var kind = ready.Dequeue();
            order.Add(kind);
            foreach (var dependent in dependents[kind])
                if (--wait[dependent] == 0)
                    ready.Enqueue(dependent);
        }

        if (order.Count != deps.Count)
            throw new Exception($"dependency cycle: {Cycle(deps, order)}");

        // 排序结果是 kind 序列;闭包拉起来的条目没有 args/条目级补充,显式条目带上自己的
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
