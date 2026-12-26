using System.Collections.Immutable;

namespace Aix.Cmd;

// 保存一次命令调用的参数、命令表和输出目标。
public class CommandContext
{
    // 只提供参数时，创建根命令表为空的调用上下文。
    public CommandContext(string[]? args)
        : this(args, new CommandCatalog(Guid.Empty, ImmutableDictionary<string, CommandInfo>.Empty)) { }

    // 用原始参数和指定的根命令创建调用上下文。
    public CommandContext(string[] args, Dictionary<string, CommandInfo> commands)
        : this(args, new CommandCatalog(Guid.Empty, commands)) { }

    // 为本次调用绑定参数和已经建好的命令清单。
    internal CommandContext(string[]? args, CommandCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
        Catalog = catalog;
    }

    // 本次调用使用的命令清单，手工提供的命令不关联程序集版本。
    internal CommandCatalog Catalog { get; }

    // 按原始顺序保存的命令行参数副本。
    public IReadOnlyList<string> Args { get; }

    // 本次调用的标准输出，支持并发写入整行。
    public TextWriter Output { get; init => field = TextWriter.Synchronized(value); } = Console.Out;
    // 本次调用的错误输出，支持并发写入整行。
    public TextWriter Error { get; init => field = TextWriter.Synchronized(value); } = Console.Error;

    // 向本次调用的标准输出写一行。
    public void WriteLine(string? text = null) => Output.WriteLine(text);
    // 向本次调用的错误输出写一行。
    public void WriteError(string? text) => Error.WriteLine(text);

    // 按名称查找本次调用可用的根命令，不区分大小写。
    // 说明：修改传入的字典不会改变这里的命令表。
    public IReadOnlyDictionary<string, CommandInfo> Commands => Catalog.Roots;
}
