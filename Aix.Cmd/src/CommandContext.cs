using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 保存一次命令调用的原始参数和输出目标。
public class CommandContext
{
    public CommandContext(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
    }

    // 具体命令的程序集加载器，负责根据 CommandInfo 加载真正的命令模块
    private CommandLoader? _loader = CommandRunner.Load;

    internal CommandContext(string[] args, CommandLoader loader) : this(args)
    {
        _loader = loader;
    }

    // 每个上下文只用于一次调用。重复执行不能退回默认装载规则。
    internal CommandLoader TakeLoader()
    {
        return Interlocked.Exchange(ref _loader, null)
               ?? throw new InvalidOperationException("Command context already used");
    }

    // 按原始顺序保存的命令行参数副本。
    public IReadOnlyList<string> Args { get; }

    // 本次调用的标准输出，支持并发写入整行。
    public TextWriter Output
    {
        get;
        init => field = TextWriter.Synchronized(value);
    } = Console.Out;

    // 本次调用的错误输出，支持并发写入整行。
    public TextWriter Error
    {
        get;
        init => field = TextWriter.Synchronized(value);
    } = Console.Error;

    // 向本次调用的标准输出写一行。
    public void WriteLine(string? text = null)
    {
        Output.WriteLine(text);
    }

    // 向本次调用的错误输出写一行。
    public void WriteError(string? text)
    {
        Error.WriteLine(text);
    }
}
