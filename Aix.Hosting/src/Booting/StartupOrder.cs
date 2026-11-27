using Aix.Core.Service;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

// 把编排清单展开成启动顺序:
//   1. 条目级 Depends 非空时,替换该服务 [Service(Depends)] 里声明的依赖(极少用)
//   2. 沿 [Service(Depends)] 把没列出来的依赖也拉进清单
//   3. 算累计权重:种子(条目级 Weight ?? [Service(Weight)],默认 1)+ 依赖它的服务的累计
//   4. 按累计从大到小排,这就是启动顺序;同分保持发现序
// 权重是启动顺序的唯一指标,依赖是形式上的声明(依赖图喂给权重算式):
// 种子 ≥ 1 保证被依赖方的累计严格大于依赖方,所以按累计排,依赖天然在前。
// 成环是数据错误,算权重时当场报
// 纯函数:登记表(Discover 的结果)由调用方传入,函数自己不碰全局 Meta 表
internal static class StartupOrder
{
    internal static List<ServiceEntry> Expand(
        IReadOnlyList<ServiceEntry> entries,
        IReadOnlyDictionary<string, Meta> registry)
    {
        var listed = Listed(entries);
        var deps = Deps(listed, registry);
        var dependents = Dependents(deps);
        var acc = Weights(deps, registry, listed, dependents);

        // 从大到小 = 启动顺序。OrderByDescending 稳定 + deps 只增不删(枚举即发现序),
        // 同分自动保持发现序,不用另排一把
        // 输出条目自带最终事实:Depends = 有效依赖,Weight = 累计权重,Amount = 实例数声明值的复写;
        // 新建条目,不改编排器手里的对象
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

    // 启动顺序表:排好的清单打成一段对齐的文本,给日志用(整表一条日志,不会跟别的线程交错)。
    // order 须来自 Expand 的结果:条目自带全部事实
    // (Weight = 累计权重,排序裁决用的就是它;Depends = 有效依赖;Amount = 实例数),不回头读登记表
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

    // 对齐文本表的渲染:表头 + 分隔线 + 行,列宽取各列最长。
    // 启动表/停止表共用,各调用方只负责摆自己的行列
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

    // 显式条目表:kind -> 清单里写的那个条目。
    // 空清单(编排器写漏了,起了个 0 服务的假节点)和同一 kind 列两次(清单写重了)都在这门口报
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

    // 依赖展开:deps = kind -> 它参与排序时用的依赖。
    // 条目级 Depends 非空时替换 [Service(Depends)] 的声明,没列出来的依赖沿声明拉进清单;
    // 顺路对账:kind 不在登记表、依赖不在登记表、依赖了非单例,都在这报
    private static Dictionary<string, string[]> Deps(
        Dictionary<string, ServiceEntry> listed,
        IReadOnlyDictionary<string, Meta> registry)
    {
        var deps = new Dictionary<string, string[]>();
        var queue = new Queue<(string Kind, string By)>();
        foreach (var kind in listed.Keys) queue.Enqueue((kind, "orchestration"));

        while (queue.Count > 0)
        {
            var (kind, by) = queue.Dequeue();
            if (deps.ContainsKey(kind)) continue;

            // 登记表只收 manifest 里列出的程序集里的服务:依赖库被懒装进来只为它的代码,
            // 里面的服务要用就得把程序集列进 manifest,提示里点出这条最常见的原因
            if (!registry.TryGetValue(kind, out var meta))
                throw new Exception(
                    $"service kind not registered: {kind} (referenced by {by}), " +
                    $"fix the orchestration or the [Service] kinds, or list the assembly that defines '{kind}' in the manifest");

            var depends = listed.TryGetValue(kind, out var entry) && entry.Depends is not null
                ? entry.Depends
                : meta.Depends;

            // 重复依赖边 = 声明写重了:累计会把被依赖方吃两遍,门口报(同"同一 kind 列两次")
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

    // 反向边:kind -> 依赖它的那些服务
    private static Dictionary<string, List<string>> Dependents(Dictionary<string, string[]> deps)
    {
        var dependents = deps.Keys.ToDictionary(kind => kind, _ => new List<string>());
        foreach (var (kind, ds) in deps)
        foreach (var dep in ds)
            dependents[dep].Add(kind);
        return dependents;
    }

    // 累计权重:种子 + 依赖它的服务的累计,每家只吃一次。
    // 种子 = 条目级 Weight ?? [Service(Weight)] 声明,门口要求 ≥ 1:
    // 被依赖方的累计 = 种子 + 依赖方的累计,严格大于任何一个依赖方,
    // 所以"按累计从大到小排"本身就是合法的启动顺序,依赖天然在前,不需要第二套排序规则。
    // 成环是数据错误(圈上的累计根本算不出来),递归里撞见"算到一半的"当场报。
    // 递归深度上限 = 最长被依赖链,现实量级无虞,数千级长链才需要换迭代写法
    private static Dictionary<string, long> Weights(
        Dictionary<string, string[]> deps,
        IReadOnlyDictionary<string, Meta> registry,
        Dictionary<string, ServiceEntry> listed,
        Dictionary<string, List<string>> dependents)
    {
        var acc = new Dictionary<string, long>();
        var onPath = new List<string>();

        long Acc(string kind)
        {
            // 撞见算到一半的 = 依赖成了圈;把走过的路径倒过来,正是"谁依赖谁"的方向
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
            // 负数/零的权重会把自己排到依赖前面去,没有正当用途,门口拦下;
            // 报错带上值的来处(条目覆盖还是特性声明),排错少绕一圈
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
