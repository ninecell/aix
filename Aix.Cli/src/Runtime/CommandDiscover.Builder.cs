using System.Collections.Immutable;
using Aix.Cmd;
using CommandDictionary = System.Collections.Generic.Dictionary<string, Aix.Cli.Runtime.CommandDeclaration>;

namespace Aix.Cli.Runtime;

internal static partial class CommandDiscover
{
    // 声明只描述单个类型；建树用的索引都是本次调用私有的，失败后也能拿同一份声明重试。
    public static Dictionary<string, CommandInfo> BuildTree(CommandDictionary commands)
    {
        var roots = new CommandDictionary(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, CommandDictionary>(StringComparer.Ordinal);
        MakeIndex(commands, roots, children);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tree = roots.Values
            .ToDictionary(n => n.Name, n
                    => BuildNode(n, n.Name, children, seen),
                StringComparer.OrdinalIgnoreCase);
        // 孤儿已在分组时拦住，剩下从根走不到的节点必定有成环的父链。
        if (seen.Count == commands.Count) return tree;

        var lost = commands.Values
            .Select(n => n.Classname)
            .Where(n => !seen.Contains(n))
            .Order(StringComparer.Ordinal);
        throw new Exception($"command parent cycle involving: {string.Join(", ", lost)}");
    }

    private static void MakeIndex(CommandDictionary commands, CommandDictionary roots,
        Dictionary<string, CommandDictionary> children)
    {
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                Register(roots, node, null);
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.Classname}): parent type '{parentType}' is not a scanned command");
            if (node.AsmName != parent.AsmName && !parent.Extensible)
                throw new Exception(
                    $"command '{node.Name}' ({node.Classname}) cannot be attached under '{parent.Name}' ({parent.Classname}): " +
                    "it does not accept sub commands from other assemblies");

            if (!children.TryGetValue(parent.Classname, out var siblings))
                children.Add(parent.Classname, siblings = new CommandDictionary(StringComparer.OrdinalIgnoreCase));
            Register(siblings, node, parent.Name);
            if (parent.Actions.FirstOrDefault(a => !a.Default &&
                    string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)) is { } action)
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{action.Name}' of command '{parent.Name}'");
        }
    }

    private static void Register(CommandDictionary siblings, CommandDeclaration node, string? parent)
    {
        if (siblings.TryAdd(node.Name, node)) return;
        var other = siblings[node.Name];
        throw new Exception(DuplicateMessage((node.Name, node.Classname), (other.Name, other.Classname), parent));
    }

    private static CommandInfo BuildNode(CommandDeclaration node, string path,
        Dictionary<string, CommandDictionary> children,
        HashSet<string> seen)
    {
        seen.Add(node.Classname);
        children.TryGetValue(node.Classname, out var subs);
        if (node.Actions.Count == 0 && subs is null)
            throw new Exception($"command '{path}' ({node.Classname}) has no [Action] method and no sub command");

        if (node.ForwardChildren && !node.Actions.Any(a => a.Default && a.Raw))
            throw new Exception($"command '{path}' ({node.Classname}) with ForwardChildren must have a default raw action");
        if (!node.ForwardChildren && (node.Actions.Count > 1 || subs is not null) &&
            node.Actions.FirstOrDefault(a => a.Default && a.Raw) is { } raw)
            throw new Exception($"command '{path}' ({node.Classname}) with default raw action '{raw.Name}' " +
                                "cannot have other actions or sub commands");

        return new CommandInfo(node.Name, node.Classname, node.Desc, node.Actions)
        {
            Path = path,
            AsmName = node.AsmName,
            Extensible = node.Extensible,
            ForwardChildren = node.ForwardChildren,
            Children = subs is null
                ? ImmutableArray<CommandInfo>.Empty
                : subs.Values.OrderBy(s => s.Name, StringComparer.Ordinal)
                    .Select(s => BuildNode(s, $"{path} {s.Name}", children, seen)).ToImmutableArray()
        };
    }

    // 名字拼写与类名都按 ordinal 排，报错不随收集顺序变化。
    private static string DuplicateMessage((string Name, string Classname) a, (string Name, string Classname) b,
        string? parent)
    {
        var shown = string.CompareOrdinal(a.Name, b.Name) <= 0 ? a.Name : b.Name;
        var kind = parent is null ? "command" : "sub command";
        var under = parent is null ? "" : $" under '{parent}'";
        var (first, second) = string.CompareOrdinal(a.Classname, b.Classname) <= 0 ? (a, b) : (b, a);
        return $"duplicate {kind} '{shown}'{under} found in {first.Classname} and {second.Classname}";
    }

    // 自加载和部署扫描可能找到同一条命令：同一身份留第一份，不同身份同名则报错。
    internal static void Merge(Dictionary<string, CommandInfo> roots, Dictionary<string, CommandInfo> incoming)
    {
        foreach (var (name, cmd) in incoming)
        {
            if (roots.TryAdd(name, cmd)) continue;
            var first = roots[name];
            if (!first.Equals(cmd))
                throw new Exception(DuplicateMessage((name, cmd.Classname), (first.Name, first.Classname), null));
        }
    }
}
