using System.Collections.Immutable;

namespace Aix.Cmd;

// 保存一次命令调用的参数、命令表和输出目标。
public class CommandContext
{
    // 保存同一次扫描得到的程序集和命令表。
    // 说明：用 object 引用程序集集合，避免命令库依赖程序集加载库。
    private sealed record Startup(object Assemblies, CommandCatalog Commands);
    // 尚未取走的启动信息，未提供或已取走时为 null。
    private Startup? _startup;

    // 创建保留启动信息的命令上下文，供动作按需取用。
    internal CommandContext(string[] args, object assemblies, CommandCatalog commands) : this(args, commands.Roots)
    {
        _startup = new Startup(assemblies, commands);
    }

    // 读取启动时的程序集集合，不取走启动信息。
    // 注意：启动信息被取走后不能再读取。
    internal T StartupAssemblies<T>() where T : class => Volatile.Read(ref _startup)?.Assemblies as T
        ?? throw new InvalidOperationException("Startup assemblies are not available");

    // 取出启动时的程序集集合和命令表，并解除上下文对启动信息的引用。
    // 注意：只有一次调用能成功取出，类型不匹配不会消耗这次机会。
    internal (T Assemblies, CommandCatalog Commands) TakeStartup<T>() where T : class
    {
        var startup = Volatile.Read(ref _startup);
        if (startup is null) throw new InvalidOperationException("Command startup is not available");
        if (startup.Assemblies is not T assemblies)
            throw new InvalidOperationException($"Unexpected startup type, expected {typeof(T).Name}");
        if (Interlocked.CompareExchange(ref _startup, null, startup) is null)
            throw new InvalidOperationException("Command startup already taken");
        return (assemblies, startup.Commands);
    }

    // 只提供参数时，创建根命令表为空的调用上下文。
    public CommandContext(string[]? args)
        : this(args, ImmutableDictionary.Create<string, CommandInfo>(StringComparer.OrdinalIgnoreCase)) { }

    // 为本次调用绑定参数和已经建好的命令表。
    internal CommandContext(string[]? args, ImmutableDictionary<string, CommandInfo> commands)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
        Commands = commands;
    }

    // 用原始参数和指定的根命令创建调用上下文。
    public CommandContext(string[] args, Dictionary<string, CommandInfo> commands)
        : this(args, commands.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase)) { }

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
    public IReadOnlyDictionary<string, CommandInfo> Commands { get; }
}
