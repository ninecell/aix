using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

public partial class AixTests
{
    [Fact]
    public async Task 启动后命令清单复用_多次调用只换输入()
    {
        var (code, _, _) = await Run("help");
        Assert.Equal(0, code);
        var first = new CommandContext(["player", "list"]);
        var second = new CommandContext(["player", "info"]);
        Assert.Same(first.Commands, second.Commands);
        Assert.Same(first.Commands, Cmd.Commands.All);
        Assert.Same(first.Commands["help"], Cmd.Commands.Get("HELP"));
        Assert.Null(Cmd.Commands.Get("no-such-root"));
        Assert.Equal(["player", "list"], first.Args);
        Assert.Equal(["player", "info"], second.Args);
    }
}
