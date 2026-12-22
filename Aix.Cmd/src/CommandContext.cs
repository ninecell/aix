using System.Collections.Immutable;

namespace Aix.Cmd;

// 一次调用的只读输入。参数按传入顺序原样保留。
public class CommandContext
{
    public CommandContext(string[]? args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
        Commands = Cmd.Commands.All;
    }

    public CommandContext(string[] args, Dictionary<string, CommandInfo> commands) : this(args)
    {
        Commands = commands.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> Args { get; }

    // 已建好的根命令按名称查找；调用方之后修改传入的集合，不会改变本次调用看到的命令。
    public IReadOnlyDictionary<string, CommandInfo> Commands { get; }
}
