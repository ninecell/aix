using Aix.Cmd;
using Aix.Cli.Runtime;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Builtin;

// 显示本次调用可用的命令及其用法。
[Command("help", Desc = "print this usage", Extensible = false)]
internal sealed class Help(CommandContext ctx) : Command(ctx)
{
    // 显示指定命令或动作的用法，未指定路径时列出根命令。
    [Action("""
            Give path segments as words or as --commands=name, in order.

            Options:
              --commands  command names (string[], optional, repeatable)
            """, Default = true, Raw = true)]
    public Task<int> ShowUsage(string[] args)
    {
        return args.Length == 0 ? ListAll() : ShowOne(ParsePath(args));
    }

    // 按输入顺序将直接给出的名称和 --commands=name 解析为命令路径。
    private string[] ParsePath(string[] args)
    {
        var path = new string[args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                path[i] = arg;
                continue;
            }

            var equals = arg.IndexOf('=');
            var option = equals < 0 ? arg : arg[..equals];
            if (!string.Equals(option, "--commands", StringComparison.OrdinalIgnoreCase))
                throw new CommandUsageException($"unknown option {option} for 'help'", CommandContext.Commands["help"]);
            if (equals < 0)
                throw new CommandUsageException("expected --commands=name", CommandContext.Commands["help"]);
            path[i] = arg[(equals + 1)..];
        }

        return path;
    }

    // 按名称列出根命令及其说明、直接子命令和具名动作摘要。
    private Task<int> ListAll()
    {
        WriteLine($"Usage: {Aix.ProgramName} <command> ...");
        WriteLine();
        WriteLine("Commands:");
        // 按终端显示宽度保留两列间距，避免宽字符导致说明错位。
        var width = CommandContext.Commands.Values.Max(c => Display.Width(c.Name)) + 2;
        // 按名称排序，使列表顺序不受程序集扫描先后影响。
        foreach (var cmd in
                 CommandContext.Commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var subs = cmd.Children.Count > 0
                ? $" (subs: {string.Join(", ", cmd.Children.Select(s => s.Name))})"
                : "";
            // 只有一个动作时，摘要不单独列出动作名。
            var actions = cmd.Actions.Count > 1
                ? $" (actions: {string.Join(", ", cmd.Actions.Where(a => !a.Default).Select(a => a.Name))})"
                : "";
            // 没有子命令且仅有默认动作时，可用动作说明补充缺失的命令说明。
            var desc = cmd.Desc != "" ? cmd.Desc : cmd.IsSole ? cmd.Actions[0].Desc : "";
            var rest = $"{desc}{subs}{actions}";
            WriteLine(Usage.Row(cmd.Name, rest, width));
        }

        return Task.FromResult(0);
    }

    // 显示指定路径对应的用法，路径无效时报告用法错误。
    private Task<int> ShowOne(string[] commands)
    {
        var found = Find(commands);
        if (found is null)
            throw new UsageException($"unknown command or action '{string.Join(' ', commands)}'");

        var (cmd, action) = found.Value;
        WriteLine(action is null
            ? Usage.Build(cmd, Aix.ProgramName, CommandContext.Commands)
            : Usage.Build(cmd, action, Aix.ProgramName, CommandContext.Commands));
        return Task.FromResult(0);
    }

    // 按路径查找命令及可选的具名动作，不区分大小写。
    // 说明：只有最后一段可以是动作名。建立命令树时已排除同级子命令和具名动作重名的情况。
    private (CommandInfo Cmd, ActionInfo? Action)? Find(string[] commands)
    {
        if (!CommandContext.Commands.TryGetValue(commands[0], out var cmd)) return null;
        for (var i = 1; i < commands.Length; i++)
        {
            var sub = cmd.Children.FirstOrDefault(s =>
                string.Equals(s.Name, commands[i], StringComparison.OrdinalIgnoreCase));
            if (sub is not null)
            {
                cmd = sub;
                continue;
            }

            if (i == commands.Length - 1 && cmd.FindNamedAction(commands[i]) is { } action)
                return (cmd, action);

            return null;
        }

        return (cmd, null);
    }
}
