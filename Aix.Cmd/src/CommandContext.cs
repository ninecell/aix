using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 为一次命令执行提供原始参数、输出目标和命令程序集加载器。
// 注意：每次执行都需要新的上下文，即使上次未找到命令也不能重用。
public class CommandContext
{
    public CommandContext(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
    }

    // 本次调用用于加载命令程序集的方法，取出后为 null。
    private CommandLoader? _loader = CommandRunner.Load;

    internal CommandContext(string[] args, CommandLoader loader) : this(args)
    {
        _loader = loader;
    }

    // 开始匹配命令前，取出本次执行的程序集加载器并将上下文标记为已使用。
    // 注意：重复取用会抛出异常，不能改用默认加载器绕过本次调用指定的加载规则。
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
