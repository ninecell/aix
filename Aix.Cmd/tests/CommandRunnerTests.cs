using System.Reflection;
using Xunit;

namespace Aix.Cmd.Tests;

public class CommandRunnerTests
{
    private sealed class Forward(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true, Raw = true)]
        public int Run(string[] args)
        {
            WriteLine(string.Join('|', args));
            return Invalid;
        }

        [Action]
        public int List()
        {
            return Ok;
        }
    }

    private sealed class Player(CommandContext ctx) : Command(ctx)
    {
        [Options]
        public sealed record Options(int Limit, string[] Name);

        [Action]
        public async Task<int> List(Options options)
        {
            WriteLine(CommandContext.Args[0]);
            await Task.Yield();
            WriteLine(string.Join('|', options.Name));
            WriteError($"limit={options.Limit}");
            return options.Limit;
        }
    }

    private static readonly CommandInfo Admin = new("admin", typeof(Forward).FullName ?? "", "",
        [new ActionInfo("Run", "", []) { Default = true, Raw = true }, new ActionInfo("List", "", [])])
    {
        ForwardChildren = true,
        Children = [new CommandInfo("player", typeof(Player).FullName ?? "", "", [new ActionInfo("List", "", [])])]
    };

    [Fact]
    public async Task 本地只执行父命令动作_其余参数原样转交()
    {
        var roots = new Dictionary<string, CommandInfo> { ["admin"] = Admin };

        Assembly Resolve(CommandInfo cmd)
        {
            Assert.Same(Admin, cmd);
            return typeof(Forward).Assembly;
        }

        using var output = new CommandOutput();
        Assert.Equal(0, await CommandRunner.Execute(new CommandContext(["admin", "list"], roots), Resolve));
        Assert.Equal(2, await CommandRunner.Execute(new CommandContext(["admin", "player", "list"], roots), Resolve));
        var ctx = new CommandContext(["admin", "--name=game", "player", "list", "--name=a b", "--name="], roots);
        Assert.Equal(2, await CommandRunner.Execute(ctx, Resolve));
        Assert.Equal($"player|list{Environment.NewLine}--name=game|player|list|--name=a b|--name={Environment.NewLine}",
            output.Finish().Output);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("list")]
    [InlineData("server")]
    public async Task 节点只认子命令_不退回根命令或父命令动作(string name)
    {
        var ctx = new CommandContext([name], new Dictionary<string, CommandInfo> { [name] = Admin });
        var error = await Assert.ThrowsAsync<UsageException>(() =>
            CommandRunner.Execute(ctx, _ => throw new InvalidOperationException(), Admin));
        Assert.Equal($"unknown command '{name}'", error.Message);
    }

    [Fact]
    public async Task 并发执行_参数输出错误和退出码各自独立()
    {
        using var outer = new CommandOutput();
        await Task.WhenAll(Enumerable.Range(1, 20).Select(async n =>
        {
            using var output = new CommandOutput();
            var ctx = new CommandContext(["Player", "list", $"--limit={n}", $"--name={n} a", "--name=", "--name=x=y"]);
            var code = await CommandRunner.Execute(ctx, _ => typeof(Player).Assembly, Admin);
            Assert.Equal(n, code);
            var (text, error) = output.Finish();
            Assert.Equal($"Player{Environment.NewLine}{n} a||x=y{Environment.NewLine}", text);
            Assert.Equal($"limit={n}{Environment.NewLine}", error);
        }));
        Assert.Equal(("", ""), outer.Finish());
    }

    [Fact]
    public async Task 同一命令并行输出_每行完整且返回后不再追加()
    {
        using var output = new CommandOutput();
        await Task.WhenAll(Enumerable.Range(0, 500).Select(i => Task.Run(() => Command.WriteLine(i.ToString()))));
        var result = output.Finish();
        Assert.Equal(Enumerable.Range(0, 500), result.Output.Split(Environment.NewLine,
            StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order());
        Command.WriteError("late");
        Assert.Equal(result, output.Finish());
    }
}
