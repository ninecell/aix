namespace Aix.Cli.Runtime;

internal static partial class Discover
{
    // 构建 command tree:
    // 每个节点沿 ParentType 挂到父节点的 Subs 下,查孤儿/环/兄弟重名/与父动作撞名,回填完整路径;
    // 返回根命令表——子命令不出现在根表里,住父节点的 Subs
    public static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandInfo> commands)
    {
        const StringComparison noCase = StringComparison.OrdinalIgnoreCase;

        // 根表按忽略大小写建键:命令名匹配全库一个口径(命令/子命令/动作/选项都不区分)。
        // 连带效果:仅大小写不同的两个名字在这里直接撞键报重名
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                // 根级同名不同类 = 真重名(收集表按类全名建键, 同一个类只有一条);大小写不同也算
                if (!roots.TryAdd(node.Name, node))
                    throw new Exception(CommandInfo.DuplicateMessage("command", node, roots[node.Name], null));
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.Classname}): parent type '{parentType}' is not a scanned command");

            // 别的程序集往它下面挂子命令,要它开放扩展(Extensible,默认开放;help/version 主动关了);
            // 同一个程序集里的嵌套/Parent 不受限
            if (node.AsmName != parent.AsmName && !parent.Extensible)
                throw new Exception(
                    $"command '{node.Name}' ({node.Classname}) cannot be attached under '{parent.Name}' ({parent.Classname}): " +
                    "it does not accept sub commands from other assemblies");

            // 两个类名都报出来:挂在同一个开放扩展的父命令下的子命令常来自不同程序集,只报一个看不出是哪两份
            if (parent.Subs.FirstOrDefault(s => string.Equals(s.Name, node.Name, noCase)) is { } sibling)
                throw new Exception(CommandInfo.DuplicateMessage("sub command", node, sibling, parent));

            // 子命令名与父命令自己的动作名撞车:运行期下一个词没法分辨指谁,扫描期就报
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, noCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");

            parent.AddSub(node);
        }

        // 子命令排序与动作一致:无论谁显示,顺序都是定的
        foreach (var node in commands.Values)
            node.SortSubs();

        // 从根走一遍:回填路径、查"既无动作又无子命令"的空节点。
        // 孤儿在上面已拦,挂完后还有节点走不到 = 父链成环
        var seen = new HashSet<CommandInfo>();
        foreach (var root in roots.Values) Walk(seen, root, "");

        // 环里的类名排好再报:lost 的顺序跟着收集表的枚举走
        var lost = commands.Values.Where(n => !seen.Contains(n)).Select(n => n.Classname).ToList();
        if (lost.Count > 0)
        {
            lost.Sort(StringComparer.Ordinal);
            throw new Exception($"command parent cycle involving: {string.Join(", ", lost)}");
        }
        return roots;
    }

    private static void Walk(HashSet<CommandInfo> seen, CommandInfo node, string parentPath)
    {
        seen.Add(node);
        node.Path = parentPath == "" ? node.Name : $"{parentPath} {node.Name}";
        if (node.Actions.Count == 0 && node.Subs.Count == 0)
            throw new Exception(
                $"command '{node.Path}' ({node.Classname}) has no [Action] method and no sub command");
        foreach (var sub in node.Subs) Walk(seen, sub, node.Path);
    }
}
