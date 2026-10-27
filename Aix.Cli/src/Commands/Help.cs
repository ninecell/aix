namespace Aix.Cli.Commands;

// help 也是普通命令:走同一条扫描-分发管线,usage 里的命令清单从 Context 现拼
[Command("help", Desc = "print this usage")]
public class Help : ICommand
{
    public int Execute(Context ctx)
    {
        ctx.Stdout.WriteLine("Usage: aix <command> [options]");
        ctx.Stdout.WriteLine();
        ctx.Stdout.WriteLine("Commands:");
        // 按名字排序输出:Dictionary 的遍历顺序不稳定(字符串哈希每进程随机),不排的话每次输出都不一样
        foreach (var cmd in
                 ctx.Commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
            ctx.Stdout.WriteLine($"  {cmd.Name,-10}{cmd.Desc}");
        return 0;
    }
}
