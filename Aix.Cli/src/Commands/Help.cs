namespace Aix.Cli.Commands;

// help 也是普通命令:走同一条扫描-分发管线,清单从 Context 的全量命令表现拼
[Command("help", Desc = "print this usage")]
public class Help(Context ctx) : CommandBase(ctx)
{
    // command 参数收 'aix help server' 里的 server——入口把裸词翻译成 --command 递进来(见 Aix.Run)
    [Action(true)]
    public Task<int> ShowUsage(string? command = null)
    {
        return command is null ? ListAll() : ShowOne(command);
    }

    private Task<int> ListAll()
    {
        Context.WriteLine("Usage: aix <command> [action] [options]");
        Context.WriteLine();
        Context.WriteLine("Commands:");
        // 按名字排序输出:Dictionary 的遍历顺序不稳定(字符串哈希每进程随机),不排的话每次输出都不一样
        foreach (var cmd in
                 Context.Commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            // 单动作命令(help/version 自己)不列动作清单,列了只有噪音
            var actions = cmd.Actions.Count > 1
                ? $" (actions: {string.Join(", ", cmd.Actions.Select(a => a.Name))})"
                : "";
            Context.WriteLine($"  {cmd.Name,-10}{cmd.Desc}{actions}");
        }

        return Task.FromResult(0);
    }

    private Task<int> ShowOne(string command)
    {
        if (!Context.Commands.TryGetValue(command, out var cmd))
        {
            Context.WriteError($"aix: unknown command '{command}', try 'aix help'");
            return Task.FromResult(2);
        }

        Context.WriteLine(Usage.Build(cmd));
        return Task.FromResult(0);
    }
}
