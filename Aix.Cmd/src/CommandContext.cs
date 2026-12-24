using System.Collections.Immutable;

namespace Aix.Cmd;

// 一次调用的只读输入。参数按传入顺序原样保留。
public class CommandContext
{
    public CommandContext(string[]? args) : this(args, Cmd.Commands.Current.Roots) { }

    internal CommandContext(string[]? args, ImmutableDictionary<string, CommandInfo> commands)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
        Commands = commands;
    }

    public CommandContext(string[] args, Dictionary<string, CommandInfo> commands)
        : this(args, commands.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase)) { }

    public IReadOnlyList<string> Args { get; }

    // 每次调用独立指定输出。同一个动作里的多个异步任务可以并行写行。
    public TextWriter Output { get; init => field = TextWriter.Synchronized(value); } = Console.Out;
    public TextWriter Error { get; init => field = TextWriter.Synchronized(value); } = Console.Error;

    public void WriteLine(string? text = null) => Output.WriteLine(text);
    public void WriteError(string? text) => Error.WriteLine(text);

    // 已建好的根命令按名称查找；调用方之后修改传入的集合，不会改变本次调用看到的命令。
    public IReadOnlyDictionary<string, CommandInfo> Commands { get; }
}
