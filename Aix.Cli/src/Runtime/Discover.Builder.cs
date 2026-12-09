using System.Collections.Immutable;
using global::Aix.Cmd;
using Siblings = System.Collections.Generic.Dictionary<string, global::Aix.Cli.Runtime.CommandDeclaration>;

namespace Aix.Cli.Runtime;

internal static partial class Discover
{
    // 声明只描述单个类型；建树用的索引都是本次调用私有的，失败后也能拿同一份声明重试。
    public static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandDeclaration> commands)
    {
        var roots = new Siblings(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, Siblings>(StringComparer.Ordinal);
        IndexDeclarations(commands, roots, children);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tree = roots.Values.ToDictionary(n => n.Name, n => BuildNode(n, n.Name, children, seen),
            StringComparer.OrdinalIgnoreCase);
        // 孤儿已在分组时拦住，剩下从根走不到的节点必定有成环的父链。
        if (seen.Count != commands.Count)
        {
            var lost = commands.Values.Select(n => n.Classname).Where(n => !seen.Contains(n)).Order(StringComparer.Ordinal);
            throw new Exception($"command parent cycle involving: {string.Join(", ", lost)}");
        }
        return tree;
    }

    private static void IndexDeclarations(Dictionary<string, CommandDeclaration> commands, Siblings roots,
        Dictionary<string, Siblings> children)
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
                children.Add(parent.Classname, siblings = new(StringComparer.OrdinalIgnoreCase));
            Register(siblings, node, parent.Name);
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");
        }
    }

    private static void Register(Siblings siblings, CommandDeclaration node, string? parent)
    {
        if (siblings.TryAdd(node.Name, node)) return;
        var other = siblings[node.Name];
        throw new Exception(DuplicateMessage((node.Name, node.Classname), (other.Name, other.Classname), parent));
    }

    private static CommandInfo BuildNode(CommandDeclaration node, string path, Dictionary<string, Siblings> children,
        HashSet<string> seen)
    {
        seen.Add(node.Classname);
        children.TryGetValue(node.Classname, out var subs);
        if (node.Actions.Count == 0 && subs is null)
            throw new Exception($"command '{path}' ({node.Classname}) has no [Action] method and no sub command");

        return new CommandInfo(node.Name, node.Classname, node.Desc, node.Actions)
        {
            Path = path,
            AsmName = node.AsmName,
            Extensible = node.Extensible,
            Subs = subs is null ? ImmutableArray<CommandInfo>.Empty : subs.Values.OrderBy(s => s.Name, StringComparer.Ordinal)
                .Select(s => BuildNode(s, $"{path} {s.Name}", children, seen)).ToImmutableArray()
        };
    }

    // 名字拼写与类名都按 ordinal 排，报错不随收集顺序变化。
    internal static string DuplicateMessage((string Name, string Classname) a, (string Name, string Classname) b,
        string? parent)
    {
        var shown = string.CompareOrdinal(a.Name, b.Name) <= 0 ? a.Name : b.Name;
        var kind = parent is null ? "command" : "sub command";
        var under = parent is null ? "" : $" under '{parent}'";
        var (first, second) = string.CompareOrdinal(a.Classname, b.Classname) <= 0 ? (a, b) : (b, a);
        return $"duplicate {kind} '{shown}'{under} found in {first.Classname} and {second.Classname}";
    }
}
