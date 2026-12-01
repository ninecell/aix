using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

public static partial class Discover
{
    // 构建 command tree:
    // 每个节点沿 ParentType 挂到父节点的 Subs 下,查孤儿/环/兄弟重名/与父动作撞名,回填完整路径;
    // 返回根命令表——子命令不出现在根表里,住父节点的 Subs
    internal static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandInfo> commands)
    {
        const StringComparison noCase = StringComparison.OrdinalIgnoreCase;

        // 根表按忽略大小写建键:命令名匹配全库一个口径(命令/子命令/动作/选项都不区分)。
        // 连带效果:仅大小写不同的两个名字在这里直接撞键报重名
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                // 根级同名不同类 = 真重名(同类在收集侧已按 FullName 去重);大小写不同也算
                if (!roots.TryAdd(node.Name, node))
                    throw new Exception(
                        $"duplicate command '{node.Name}' found in {node.Classname} and {roots[node.Name].Classname}");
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

            if (parent.Subs.Any(s => string.Equals(s.Name, node.Name, noCase)))
                throw new Exception(
                    $"duplicate sub command '{node.Name}' under '{parent.Name}' ({node.Classname})");

            // 子命令名与父命令自己的动作名撞车:运行期下一个词没法分辨指谁,扫描期就报
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, noCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");

            parent.Subs.Add(node);
        }

        // 子命令排序与动作一致:无论谁显示,顺序都是定的
        foreach (var node in commands.Values)
            node.Subs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        // 从根走一遍:回填路径、查"既无动作又无子命令"的空节点。
        // 孤儿在上面已拦,挂完后还有节点走不到 = 父链成环
        var seen = new HashSet<CommandInfo>();
        foreach (var root in roots.Values) Walk(seen, root, "");

        var lost = commands.Values.Where(n => !seen.Contains(n)).ToList();
        if (lost.Count > 0)
            throw new Exception(
                $"command parent cycle involving: {string.Join(", ", lost.Select(n => n.Classname))}");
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
