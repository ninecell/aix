using CommandDictionary = System.Collections.Generic.Dictionary<string, Aix.Cmd.Runtime.CommandDeclaration>;

namespace Aix.Cmd.Runtime;

internal static partial class CommandDiscover
{
    // 根据命令声明建立命令树，返回按名称索引的根命令。
    // 说明：构建过程中不修改声明，失败后可用同一组声明重试。
    internal static CommandTree BuildTree(CommandDictionary commands)
    {
        var roots = new CommandDictionary(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, CommandDictionary>(StringComparer.Ordinal);
        MakeIndex(commands, roots, children);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tree = new CommandTree(roots.Values.Select(n => BuildNode(n, n.Name, children, seen)), isRoot: true);
        // 已排除父命令缺失的情况；仍无法从根到达的命令，其父级关系必然包含循环。
        if (seen.Count == commands.Count) return tree;

        var lost = commands.Values
            .Select(n => n.Classname)
            .Where(n => !seen.Contains(n))
            .Order(StringComparer.Ordinal);
        throw new Exception($"command parent cycle involving: {string.Join(", ", lost)}");
    }

    // 按父命令将声明分组，检查父命令、扩展权限和同级名称冲突。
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

            if (!commands.TryGetValue(parentType, out var parent) ||
                node.ParentAssembly is { } assembly && !string.Equals(assembly, parent.AsmName, StringComparison.OrdinalIgnoreCase))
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

    // 在同级命令中登记一个命令，重名时报告冲突双方。
    private static void Register(CommandDictionary siblings, CommandDeclaration node, string? parent)
    {
        if (siblings.TryAdd(node.Name, node)) return;
        var other = siblings[node.Name];
        throw new Exception(DuplicateMessage((node.Name, node.Classname), (other.Name, other.Classname), parent));
    }

    // 检查命令的动作组合，递归创建带完整路径的命令及其子命令。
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
                ? CommandTree.Empty
                : new CommandTree(subs.Values.Select(s => BuildNode(s, $"{path} {s.Name}", children, seen)))
        };
    }

    // 生成包含两个冲突类名的命令重名提示。
    // 说明：按字符编码顺序确定命令名的拼写和类名顺序，使提示不依赖收集顺序。
    private static string DuplicateMessage((string Name, string Classname) a, (string Name, string Classname) b,
        string? parent)
    {
        var shown = string.CompareOrdinal(a.Name, b.Name) <= 0 ? a.Name : b.Name;
        var kind = parent is null ? "command" : "sub command";
        var under = parent is null ? "" : $" under '{parent}'";
        var (first, second) = string.CompareOrdinal(a.Classname, b.Classname) <= 0 ? (a, b) : (b, a);
        return $"duplicate {kind} '{shown}'{under} found in {first.Classname} and {second.Classname}";
    }
}
