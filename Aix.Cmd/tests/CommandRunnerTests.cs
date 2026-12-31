using Aix.Alc;
using Xunit;

namespace Aix.Cmd.Tests;

// 验证父命令按规则转发参数，且并发调用的输出和退出码互不影响。
public class CommandRunnerTests : IDisposable
{
    [Command("admin", ForwardChildren = true)]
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

    [Command("player", Parent = typeof(Forward))]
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

    [Command("item", Parent = typeof(Player))]
    private sealed class Item(CommandContext ctx) : Command(ctx)
    {
        [Action]
        public int Add(int count) => count;
    }

    [Command("ctor", Parent = typeof(Player))]
    private sealed class Overloaded : Command
    {
        public Overloaded(CommandContext ctx) : base(ctx) { }
        public Overloaded(CommandContext ctx, __arglist) : base(ctx) => throw new InvalidOperationException();

        [Action(Default = true)]
        public int Run() => Ok;
    }

    [Fact]
    public async Task 有可变参数重载时仍选择普通命令构造函数()
    {
        using var registration = ProcessAssemblies.Register(Source);
        Assert.Equal(Command.Ok, await Commands.Get("admin").Execute(new CommandContext(["player", "ctor"])));
    }

    // 测试命令与测试代码位于同一程序集，扫描测试输出目录即可发现这些命令。
    private static readonly Assemblies Source = Assemblies.Scan([AppContext.BaseDirectory]);
    private readonly CommandTree _root = Commands.Scan(Source);

    public void Dispose() => _root.Dispose();

    [Fact]
    public void 查询根命令与直接子命令不区分大小写()
    {
        var admin = Assert.IsType<CommandInfo>(_root.Get("ADMIN"));
        Assert.Same(admin, Assert.Single(Commands.All()));
        Assert.Same(admin.Children, Commands.Get("admin"));
        Assert.Same(Assert.Single(admin.Children), admin.Children.Get("pLaYeR"));
        Assert.Null(admin.Children.Get("list"));
        Assert.Null(_root.Get("player"));
    }

    [Fact]
    public void 重复扫描不会替换已登记的命令树()
    {
        var admin = Commands.Get("admin");
        Assert.Throws<InvalidOperationException>(() => Commands.Scan(Assemblies.FromFiles([])));
        Assert.Same(admin, Commands.Get("admin"));
    }

    [Fact]
    public async Task 本地只执行父命令动作_其余参数原样转交()
    {
        using var registration = ProcessAssemblies.Register(Source);

        using var output = new StringWriter();
        Assert.Equal(0, await _root.Execute(new CommandContext(["admin", "list"]) { Output = output }));
        Assert.Equal(2, await _root.Execute(new CommandContext(["admin", "player", "list"]) { Output = output }));
        string[] args = ["admin", "--name=game", "player", "list", "--name=a b", "--name="];
        Assert.Equal(2, await _root.Execute(new CommandContext(args) { Output = output }));
        Assert.Equal($"player|list{Environment.NewLine}--name=game|player|list|--name=a b|--name={Environment.NewLine}",
            output.ToString());
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("list")]
    [InlineData("server")]
    public async Task 节点只认子命令_不退回根命令或父命令动作(string name)
    {
        var error = await Assert.ThrowsAsync<UsageException>(() => Commands.Get("admin").Execute(new CommandContext([name])));
        Assert.Equal($"unknown command '{name}'", error.Message);
    }

    [Fact]
    public void 父命令不存在时取得子树失败_不能退回根命令()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Commands.Get("missing"));
        Assert.Equal("missing commands are not available", error.Message);
    }

    [Fact]
    public async Task 并发执行_参数输出错误和退出码各自独立()
    {
        using var registration = ProcessAssemblies.Register(Source);
        var tree = Commands.Get("ADMIN");
        await Task.WhenAll(Enumerable.Range(1, 20).Select(async n =>
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            string[] args = ["Player", "list", $"--limit={n}", $"--name={n} a", "--name=", "--name=x=y"];
            var ctx = new CommandContext(args) { Output = output, Error = error };
            var code = await tree.Execute(ctx);
            Assert.Equal(n, code);
            Assert.Equal($"Player{Environment.NewLine}{n} a||x=y{Environment.NewLine}", output.ToString());
            Assert.Equal($"limit={n}{Environment.NewLine}", error.ToString());
        }));
    }

    [Fact]
    public async Task 子树空输入不会执行根帮助或父级动作()
    {
        var tree = Commands.Get("admin");
        await Assert.ThrowsAsync<UsageException>(() => tree.Execute(new CommandContext([])));
        var player = Assert.IsType<CommandInfo>(tree.Get("player"));
        var item = Assert.IsType<CommandInfo>(player.Children.Get("item"));
        Assert.Same(CommandTree.Empty, item.Children);
        await Assert.ThrowsAsync<UsageException>(() => item.Children.Execute(new CommandContext(["add"])));
        await Assert.ThrowsAsync<UsageException>(() => player.Children.Execute(new CommandContext(["list"])));
    }

    [Fact]
    public async Task 从不同层级的子树出发_一次执行即可选择深层动作()
    {
        using var registration = ProcessAssemblies.Register(Source);
        var admin = Commands.Get("admin");
        var player = Assert.IsType<CommandInfo>(admin.Get("player"));
        var ctx = new CommandContext(["Player", "ITEM", "add", "--count=7"]);
        Assert.Equal(7, await admin.Execute(ctx));
        Assert.Equal(8, await player.Children.Execute(new CommandContext(["item", "Add", "--count=8"])));
        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.Execute(ctx));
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
