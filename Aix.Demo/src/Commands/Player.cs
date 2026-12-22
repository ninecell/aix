using Aix.Cmd;
using Aix.Hosting;
using Aix.Hosting.Commands;

namespace Aix.Demo.Commands;

[Command("player", Parent = typeof(Admin), Desc = "demo player commands")]
public sealed class Player(CommandContext ctx) : Command(ctx)
{
    [Action("list demo players")]
    public int List(int limit = 10, string[]? name = null)
    {
        if (limit < 0) throw new UsageException("--limit must be non-negative");

        // Demo 没有玩家服务。用示例名字演示筛选，进程号用来核对命令确实运行在节点里。
        WriteLine($"node={Node.Name()} pid={Environment.ProcessId}");
        string[] players = ["Alice", "Bob", "Chris Lee"];
        var matches = name is not { Length: > 0 } ? players : players.Where(p => name.Contains(p));
        foreach (var player in matches.Take(limit)) WriteLine(player);
        return Ok;
    }
}
