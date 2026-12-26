using Aix.Cmd;
using Aix.Hosting;
using Aix.Hosting.Commands;

namespace Aix.Demo.Commands;

// 演示如何通过管理命令查询玩家。
[Command("player", Parent = typeof(Admin), Desc = "demo player commands")]
public sealed class Player(CommandContext ctx) : Command(ctx)
{
    // 按名称和数量限制列出示例玩家。
    [Action("list demo players")]
    public int List(int limit = 10, string[]? name = null)
    {
        if (limit < 0) throw new UsageException("--limit must be non-negative");

        // 示例节点没有玩家服务，使用固定名单；输出进程号便于核对命令是否在节点内执行。
        WriteLine($"node={Node.Name()} pid={Environment.ProcessId}");
        string[] players = ["Alice", "Bob", "Chris Lee"];
        var matches = name is not { Length: > 0 } ? players : players.Where(p => name.Contains(p));
        foreach (var player in matches.Take(limit)) WriteLine(player);
        return Ok;
    }
}
