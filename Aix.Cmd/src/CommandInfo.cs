using System.Collections.Immutable;

namespace Aix.Cmd;

// 描述命令树中的一个命令及其动作和子命令。
// 说明：只保留描述信息，不持有声明命令的类型或程序集对象。
public sealed class CommandInfo(string name, string classname, string desc, IReadOnlyList<ActionInfo> actions)
{
    // 命令在当前层级使用的名称，不包含父命令路径。
    public string Name { get; } = name;
    // 声明命令的类的完整名称。
    public string Classname { get; } = classname;
    // 帮助页显示的命令说明。
    public string Desc { get; } = desc;
    // 本级命令声明的全部动作，不包括子命令的动作。
    public IReadOnlyList<ActionInfo> Actions { get; } = actions.ToImmutableArray();

    // 声明命令的程序集简单名称，用于区分不同程序集中的同名命令类。
    public string AsmName { get; init; } = "";
    // 是否允许其他程序集为此命令添加直接子命令。
    public bool Extensible { get; init; } = CommandAttribute.DefaultExtensible;

    // 是否将子命令及其参数交给默认动作转发。
    public bool ForwardChildren { get; init; }

    // 按名称查找非默认动作，不区分大小写。
    internal ActionInfo? FindNamedAction(string name)
    {
        return Actions.FirstOrDefault(a => !a.Default && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // 从根到本节点的完整命令路径，如 "admin sys"。
    public string Path { get; init; } = name;

    // 此命令的直接子命令。
    public IReadOnlyList<CommandInfo> Children
    {
        get;
        init => field = [.. value];
    } = ImmutableArray<CommandInfo>.Empty;

    // 此命令是否只有一个默认动作且没有子命令。
    public bool IsSole => Children.Count == 0 && Actions is [{ Default: true }];

    // 返回命令名称、声明类和说明，便于定位命令。
    public override string ToString()
    {
        return $"{{Name:{Name}, Type:{Classname}, Desc:{Desc}}}";
    }

    // 按命令名、类全名和程序集简单名称判断两个命令是否相同。
    public override bool Equals(object? obj)
    {
        return obj is CommandInfo other
               && Name == other.Name && Classname == other.Classname && AsmName == other.AsmName;
    }

    // 根据命令名、类全名和程序集名计算哈希值。
    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Classname, AsmName);
    }
}
