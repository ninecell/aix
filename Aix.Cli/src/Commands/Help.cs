using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli.Commands;

// help 也是普通命令:走同一条扫描-分发管线,清单从 Context 的全量命令表现拼
[Command("help", Desc = "print this usage")]
public class Help(Context ctx) : Command(ctx)
{
    // 'aix help server start' 的 [server, start]:分发把路径裸词翻译成重复的 --commands 选项进来
    // (见 Aix.Run),直接敲 --commands=server 效果相同;没给 = 空数组 = 根清单。
    // 参数名不用 path:命令行面上 path 太容易读成文件系统路径,而值只是逐级命令名
    [Action(true)]
    public Task<int> ShowUsage([Desc("command names")] string[] commands)
    {
        return commands.Length == 0 ? ListAll() : ShowOne(commands);
    }

    private Task<int> ListAll()
    {
        WriteLine("Usage: aix <command> [action] [options]");
        WriteLine();
        WriteLine("Commands:");
        // 列宽 = 全表最宽名字 + 两格空隙(名字恰好占满列宽也留得出空隙),
        // 垫宽按显示列算(CJK/全角占 2 列),中英文混排不错位
        var width = Context.Commands.Values.Max(c => Display.Width(c.Name)) + 2;
        // 按名字排序输出:Dictionary 的遍历顺序不稳定(字符串哈希每进程随机),不排的话每次输出都不一样。
        // 只列根命令,子命令住父节点的用法页里
        foreach (var cmd in
                 Context.Commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var subs = cmd.Subs.Count > 0
                ? $" (subs: {string.Join(", ", cmd.Subs.Select(s => s.Name))})"
                : "";
            // 单动作命令(help/version 自己)不列动作清单,列了只有噪音
            var actions = cmd.Actions.Count > 1
                ? $" (actions: {string.Join(", ", cmd.Actions.Select(a => a.Name))})"
                : "";
            var rest = $"{cmd.Desc}{subs}{actions}";
            WriteLine(Usage.Row(cmd.Name, rest, width));
        }

        return Task.FromResult(0);
    }

    private Task<int> ShowOne(string[] commands)
    {
        var cmd = Find(commands);
        if (cmd is null)
        {
            WriteError($"aix: unknown command '{string.Join(' ', commands)}', try 'aix help'");
            return Task.FromResult(2);
        }

        WriteLine(Usage.Build(cmd));
        return Task.FromResult(0);
    }

    // 按路径段找命令节点:[admin, sys] = 根 admin 下的 sys;任何一段对不上返回 null。
    // 每段都忽略大小写:根表本身是 NoCase 字典,子命令段跟着同一口径
    private CommandInfo? Find(string[] commands)
    {
        if (!Context.Commands.TryGetValue(commands[0], out var cmd)) return null;
        foreach (var name in commands[1..])
        {
            cmd = cmd.Subs.FirstOrDefault(s =>
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (cmd is null) return null;
        }

        return cmd;
    }
}
