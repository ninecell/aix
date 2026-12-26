using System.Reflection;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cmd.Tests;

// 验证父命令按规则转发参数，且并发调用的输出和退出码互不影响。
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

        using var output = new StringWriter();
        CommandContext Context(string[] args) => new(args, roots) { Output = output };
        Assert.Equal(0, await CommandRunner.Execute(Context(["admin", "list"]), Resolve));
        Assert.Equal(2, await CommandRunner.Execute(Context(["admin", "player", "list"]), Resolve));
        var ctx = Context(["admin", "--name=game", "player", "list", "--name=a b", "--name="]);
        Assert.Equal(2, await CommandRunner.Execute(ctx, Resolve));
        Assert.Equal($"player|list{Environment.NewLine}--name=game|player|list|--name=a b|--name={Environment.NewLine}",
            output.ToString());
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
        await Task.WhenAll(Enumerable.Range(1, 20).Select(async n =>
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var ctx = new CommandContext(["Player", "list", $"--limit={n}", $"--name={n} a", "--name=", "--name=x=y"])
                { Output = output, Error = error };
            var code = await CommandRunner.Execute(ctx, _ => typeof(Player).Assembly, Admin);
            Assert.Equal(n, code);
            Assert.Equal($"Player{Environment.NewLine}{n} a||x=y{Environment.NewLine}", output.ToString());
            Assert.Equal($"limit={n}{Environment.NewLine}", error.ToString());
        }));
    }

    [Fact]
    public async Task 同一命令并行输出_每行完整()
    {
        using var output = new StringWriter();
        var ctx = new CommandContext([]) { Output = output };
        await Task.WhenAll(Enumerable.Range(0, 500).Select(i => Task.Run(() => ctx.WriteLine(i.ToString()))));
        Assert.Equal(Enumerable.Range(0, 500), output.ToString().Split(Environment.NewLine,
            StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order());
    }
}
