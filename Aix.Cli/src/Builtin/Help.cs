using Aix.Cmd;
using Aix.Cli.Runtime;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Builtin;

// help 也是普通命令:走同一条扫描-分发管线,清单从本次启动的命令表生成
[Command("help", Desc = "print this usage", Extensible = false)]
internal sealed class Help(CommandContext ctx) : Command(ctx)
{
    [Action("""
            Give path segments as words or as --commands=name, in order.

            Options:
              --commands  command names (string[], optional, repeatable)
            """, Default = true, Raw = true)]
    public Task<int> ShowUsage(string[] args)
    {
        return args.Length == 0 ? ListAll() : ShowOne(ParsePath(args));
    }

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

    private Task<int> ListAll()
    {
        WriteLine($"Usage: {Aix.ProgramName} <command> ...");
        WriteLine();
        WriteLine("Commands:");
        // 列宽 = 全表最宽名字 + 两格空隙(名字恰好占满列宽也留得出空隙),
        // 垫宽按显示列算(CJK/全角占 2 列),中英文混排不错位
        var width = CommandContext.Commands.Values.Max(c => Display.Width(c.Name)) + 2;
        // 按名字排序输出:Dictionary 的遍历顺序不稳定(字符串哈希每进程随机),不排的话每次输出都不一样。
        // 只列根命令,子命令住父节点的用法页里
        foreach (var cmd in
                 CommandContext.Commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var subs = cmd.Children.Count > 0
                ? $" (subs: {string.Join(", ", cmd.Children.Select(s => s.Name))})"
                : "";
            // 单动作命令(help/version 自己)不列动作清单,列了只有噪音
            var actions = cmd.Actions.Count > 1
                ? $" (actions: {string.Join(", ", cmd.Actions.Where(a => !a.Default).Select(a => a.Name))})"
                : "";
            // 命令没写 Desc 时,单默认动作命令拿动作的 Desc 顶上(与用法页同一规则)
            var desc = cmd.Desc != "" ? cmd.Desc : cmd.IsSole ? cmd.Actions[0].Desc : "";
            var rest = $"{desc}{subs}{actions}";
            WriteLine(Usage.Row(cmd.Name, rest, width));
        }

        return Task.FromResult(0);
    }

    private Task<int> ShowOne(string[] commands)
    {
        var found = Find(commands);
        // 路径对不上 = 用法错:抛给入口统一打印(一行错误加提示,退出码 2)
        if (found is null)
            throw new UsageException($"unknown command or action '{string.Join(' ', commands)}'");

        var (cmd, action) = found.Value;
        // 末段落到动作 = 问这一条动作的用法,给动作自己的页;否则给整条命令的页
        WriteLine(action is null
            ? Usage.Build(cmd, Aix.ProgramName, CommandContext.Commands)
            : Usage.Build(cmd, action, Aix.ProgramName, CommandContext.Commands));
        return Task.FromResult(0);
    }

    // 按路径段找节点:[admin, sys] = 根 admin 下的 sys;最后一段也认动作,
    // [server, start] = server 命令的 start 动作(返回动作非 null)。
    // 每段都忽略大小写:根表本身是 NoCase 字典,子命令段/动作段跟着同一口径;
    // 子命令与动作名不许同名(建树时已拦),同一段是子命令还是动作没有歧义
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

            // 不是子命令:只有最后一段才可能是动作,中间段对不上就是敲错。
            if (i == commands.Length - 1 && cmd.FindNamedAction(commands[i]) is { } action)
                return (cmd, action);

            return null;
        }

        return (cmd, null);
    }
}
