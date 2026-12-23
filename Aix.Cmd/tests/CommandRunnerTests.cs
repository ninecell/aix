using System.Reflection;
using Aix.Cmd.Runtime;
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

        var selected = new List<ActionInfo>();
        Assembly Resolve(CommandInfo cmd, ActionInfo action)
        {
            Assert.Same(Admin, cmd);
            selected.Add(action);
            return typeof(Forward).Assembly;
        }

        using var output = new StringWriter();
        CommandContext Context(string[] args) => new(args, roots) { Output = output };
        Assert.Equal(0, await CommandRunner.Execute(Context(["admin", "list"]), Resolve));
        Assert.Equal(2, await CommandRunner.Execute(Context(["admin", "player", "list"]), Resolve));
        var ctx = Context(["admin", "--name=game", "player", "list", "--name=a b", "--name="]);
        Assert.Equal(2, await CommandRunner.Execute(ctx, Resolve));
        Assert.Collection(selected,
            action => Assert.Same(Admin.Actions[1], action),
            action => Assert.Same(Admin.Actions[0], action),
            action => Assert.Same(Admin.Actions[0], action));
        Assert.Equal($"player|list{Environment.NewLine}--name=game|player|list|--name=a b|--name={Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public async Task 扫描与实际方法的宿主标记冲突时不执行()
    {
        var action = new ActionInfo("List", "", []) { Host = true };
        var cmd = new CommandInfo("test", typeof(Forward).FullName!, "", [action]);
        var ctx = new CommandContext([cmd.Name, "list"], new Dictionary<string, CommandInfo> { [cmd.Name] = cmd });
        var error = await Assert.ThrowsAsync<Exception>(() =>
            CommandRunner.Execute(ctx, (_, _) => typeof(Forward).Assembly));
        Assert.Contains("host", error.Message);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("list")]
    [InlineData("server")]
    public async Task 节点只认子命令_不退回根命令或父命令动作(string name)
    {
        var ctx = new CommandContext([name], new Dictionary<string, CommandInfo> { [name] = Admin });
        var error = await Assert.ThrowsAsync<UsageException>(() =>
            CommandRunner.Execute(ctx, (_, _) => throw new InvalidOperationException(), Admin));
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
            var code = await CommandRunner.Execute(ctx, (_, _) => typeof(Player).Assembly, Admin);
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
