using Aix.Cmd;
using Aix.Cli.Commands;

namespace Aix.Cli.Runtime;

// 每次启动一份命令表。业务命令的构造参数是 Context，只能看到同一次调用的输入。
internal sealed class CliContext : Context
{
    internal CliContext(string[] args) : base(args, StartsWithBuild(args) ? 1 : args.Length) { }

    // build 后面的词由 dotnet 解释；aix 只用第一个词分发，完整输入仍在 Args 中。
    internal bool IsBuild => StartsWithBuild(Args);

    private static bool StartsWithBuild(IReadOnlyList<string> args) =>
        args.Count > 0 && string.Equals(args[0], Build.Name, StringComparison.OrdinalIgnoreCase);

    private readonly Dictionary<string, CommandInfo> _commands = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, CommandInfo> Commands => _commands;

    internal CommandInfo? FindCommand(string name) => _commands.GetValueOrDefault(name);

    internal void AddCommands(IEnumerable<CommandInfo> commands)
    {
        foreach (var cmd in commands)
        {
            // aix.dll 的命令先自加载，随后又在部署扫描中出现；同一身份保留第一份。
            if (_commands.TryAdd(cmd.Name, cmd)) continue;
            var first = _commands[cmd.Name];
            if (!first.Equals(cmd))
                throw new Exception(CommandInfo.DuplicateMessage("command", cmd, first, null));
        }
    }
}
