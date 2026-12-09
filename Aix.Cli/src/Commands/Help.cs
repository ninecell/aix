using Aix.Cmd;
using Aix.Cli.Runtime;

namespace Aix.Cli.Commands;

// help 也是普通命令:走同一条扫描-分发管线,清单从本次启动的命令表生成
[Command("help", Desc = "print this usage", Extensible = false)]
internal sealed class Help : Command
{
    private readonly IReadOnlyDictionary<string, CommandInfo> _commands;

    public Help(Context ctx) : base(ctx)
    {
        // Runner 用本次启动的 CliContext 构造命令；帮助页与分发读取同一张表。
        _commands = ((CliContext)ctx).Commands;

        // 将传入的参数封装到 option 中, 如:
        // aix help server start
        while (ctx.PopWord() is { } w)
            ctx.AddOption("commands", w);
    }

    internal static bool IsBuildHelp(string[] args)
    {
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        const string option = "--commands=" + Build.Name;
        return args switch
        {
            [var only] => string.Equals(only, option, cmp),
            [var first, var second] => string.Equals(first, "help", cmp)
                ? string.Equals(second, Build.Name, cmp) || string.Equals(second, option, cmp)
                : string.Equals(first, option, cmp) && string.Equals(second, "help", cmp),
            _ => false
        };
    }

    // 根表里的自己:Find 里认出"解析到的就是 help 命令"用——比名字,是身份
    private CommandInfo Self => _commands["help"];

    // 'aix help server start' 的 [server, start]:构造时把剩下的路径裸词转成重复的 --commands 选项
    // (见上面的构造函数),直接敲 --commands=server 效果相同;没给 = 空数组 = 根清单。
    // 路径逐级是命令/子命令,最后一段也可以是动作(aix help server start = start 动作的用法页)
    // 参数名不用 path:命令行面上 path 太容易读成文件系统路径,而值只是逐级命令名
    [Action(true)]
    public Task<int> ShowUsage([Desc("command names")] string[] commands)
    {
        return commands.Length == 0 ? ListAll() : ShowOne(commands);
    }

    private Task<int> ListAll()
    {
        WriteLine($"Usage: {Aix.ProgramName} <command> [action] [options]");
        WriteLine();
        WriteLine("Commands:");
        // 列宽 = 全表最宽名字 + 两格空隙(名字恰好占满列宽也留得出空隙),
        // 垫宽按显示列算(CJK/全角占 2 列),中英文混排不错位
        var width = _commands.Values.Max(c => Display.Width(c.Name)) + 2;
        // 按名字排序输出:Dictionary 的遍历顺序不稳定(字符串哈希每进程随机),不排的话每次输出都不一样。
        // 只列根命令,子命令住父节点的用法页里
        foreach (var cmd in
                 _commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var subs = cmd.Subs.Count > 0
                ? $" (subs: {string.Join(", ", cmd.Subs.Select(s => s.Name))})"
                : "";
            // 单动作命令(help/version 自己)不列动作清单,列了只有噪音
            var actions = cmd.Actions.Count > 1
                ? $" (actions: {string.Join(", ", cmd.Actions.Select(a => a.Name))})"
                : "";
            // 命令没写 Desc 时,单默认动作命令拿动作的 Desc 顶上(与用法页同一规则)
            var desc = cmd.Desc != "" ? cmd.Desc : cmd.Sole ? cmd.Actions[0].Desc : "";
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
            ? Usage.Build(cmd, Aix.ProgramName)
            : Usage.Build(cmd, action, Aix.ProgramName));
        return Task.FromResult(0);
    }

    // 按路径段找节点:[admin, sys] = 根 admin 下的 sys;最后一段也认动作,
    // [server, start] = server 命令的 start 动作(返回动作非 null)。
    // 每段都忽略大小写:根表本身是 NoCase 字典,子命令段/动作段跟着同一口径;
    // 子命令与动作名不许同名(建树时已拦),同一段是子命令还是动作没有歧义
    private (CommandInfo Cmd, ActionInfo? Action)? Find(string[] commands)
    {
        if (!_commands.TryGetValue(commands[0], out var cmd)) return null;
        for (var i = 1; i < commands.Length; i++)
        {
            var sub = cmd.Subs.FirstOrDefault(s =>
                string.Equals(s.Name, commands[i], StringComparison.OrdinalIgnoreCase));
            if (sub is not null)
            {
                cmd = sub;
                continue;
            }

            // 不是子命令:只有最后一段才可能是动作,中间段对不上就是敲错。
            // help 和根命令 build 的裸词都是数据，不能把它们的方法名教成动作词。
            if (i == commands.Length - 1
                && cmd.Actions.FirstOrDefault(a =>
                    string.Equals(a.Name, commands[i], StringComparison.OrdinalIgnoreCase)) is { } action)
                return ReferenceEquals(cmd, Self) || ReferenceEquals(cmd, _commands.GetValueOrDefault(Build.Name))
                    ? (cmd, null) : (cmd, action);

            return null;
        }

        return (cmd, null);
    }
}
