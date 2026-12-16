using System.Collections.Immutable;

namespace Aix.Cmd;

// 命令树中的一个节点。只保留命令的描述与结构，不持有声明它的类型或程序集对象。
public sealed class CommandInfo(string name, string classname, string desc, IReadOnlyList<ActionInfo> actions)
{
    public string Name { get; } = name;
    public string Classname { get; } = classname;
    public string Desc { get; } = desc;
    public IReadOnlyList<ActionInfo> Actions { get; } = actions.ToImmutableArray();

    // 所在程序集的简单名。同名、同类但来自不同程序集的命令不是同一条命令。
    public string AsmName { get; init; } = "";
    public bool Extensible { get; init; } = CommandAttribute.DefaultExtensible;

    public bool ForwardChildren { get; init; }

    internal ActionInfo? FindNamedAction(string name)
    {
        return Actions.FirstOrDefault(a => !a.Default && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // 从根到本节点的完整命令路径，如 "admin sys"。
    public string Path { get; init; } = name;

    public IReadOnlyList<CommandInfo> Children
    {
        get;
        init => field = [.. value];
    } = ImmutableArray<CommandInfo>.Empty;

    // 没有子命令且只有一个默认动作时，命令名本身已足以选中动作。
    public bool IsSole => Children.Count == 0 && Actions is [{ Default: true }];

    public override string ToString()
    {
        return $"{{Name:{Name}, Type:{Classname}, Desc:{Desc}}}";
    }

    public override bool Equals(object? obj)
    {
        return obj is CommandInfo other
               && Name == other.Name && Classname == other.Classname && AsmName == other.AsmName;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Classname, AsmName);
    }
}
