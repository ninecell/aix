using System.Collections.Immutable;

namespace Aix.Cmd;

// 一次调用的只读输入。参数按传入顺序原样保留。
public class CommandContext
{
    // 命令只依赖自己的上下文，不需要引用负责装载程序集的库。
    private sealed record Startup(object Assemblies, CommandCatalog Commands);
    private Startup? _startup;

    internal CommandContext(string[] args, object assemblies, CommandCatalog commands) : this(args, commands.Roots)
    {
        _startup = new Startup(assemblies, commands);
    }

    // 解析命令时只借用，动作接手后，上下文就不再持有整份程序集。
    internal T StartupAssemblies<T>() where T : class => Volatile.Read(ref _startup)?.Assemblies as T
        ?? throw new InvalidOperationException("Startup assemblies are not available");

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
