using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

public partial class AixTests
{
    [Fact]
    public async Task 无关程序集和命令碰巧叫Hosting和server_普通动作仍用临时环境且失败释放()
    {
        // 用空程序集走到类解析这一步，不把整个服务器引入测试进程。
        var dir = Directory.CreateTempSubdirectory("aix-hosting-");
        try
        {
            const string name = "Aix.Hosting";
            var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            assembly.DefineDynamicModule(name);
            assembly.Save(Path.Combine(dir.FullName, name + ".dll"));
            Metadata.Clear();
            Metadata.Scan([dir.FullName]);
            var before = ContextIds();
            var cmd = new CommandInfo("server", "Missing.Server", "", [new ActionInfo("Start", "", [])])
                { AsmName = name };
            var ctx = new CommandContext([cmd.Name, "start"], new Dictionary<string, CommandInfo> { [cmd.Name] = cmd });
            var error = await Assert.ThrowsAsync<Exception>(() => Aix.Execute(ctx));
            Assert.Contains("command class 'Missing.Server' not found", error.Message);
            var context = ExecutedContext(before, name);
            Assert.Equal(ContextKind.Temporary, context.Kind);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 外部宿主不依赖程序集命令和动作名_成功失败均释放共享环境(bool fail)
    {
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "launch", $"--fail={fail}");
        Assert.Equal(fail ? Command.Error : Command.Ok, code);
        if (fail) Assert.Contains("launch failed", error);
        else Assert.Empty(error);
        var context = ExecutedContext(before, "SampleHot");
        Assert.Equal(ContextKind.Shared, context.Kind);
        Assert.Equal("hot-demo", context.Owner);
    }

    [Fact]
    public async Task 已在默认环境的宿主动作不能降级执行()
    {
        var before = ContextIds();
        var (code, output, error) = await Run("bare");
        Assert.Equal(Command.Error, code);
        Assert.Empty(output);
        Assert.Contains("host action", error);
        Assert.Contains("default", error);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 内置命令的复用路径也拒绝宿主标记()
    {
        var before = ContextIds();
        var action = new ActionInfo("Print", "", []) { Default = true, Host = true };
        var cmd = new CommandInfo("version", typeof(Builtin.Version).FullName!, "", [action])
            { AsmName = typeof(Aix).Assembly.GetName().Name! };
        var ctx = new CommandContext([cmd.Name], new Dictionary<string, CommandInfo> { [cmd.Name] = cmd });
        var error = await Assert.ThrowsAsync<Exception>(() => Aix.Execute(ctx));
        Assert.Contains("default", error.Message);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 同一命令并行输出_每行完整且返回后不再追加()
    {
        using var output = new Output();
        await Task.WhenAll(Enumerable.Range(0, 500).Select(i => Task.Run(() => Output.WriteLine(i.ToString()))));
        var result = output.Finish();
        Assert.Equal(Enumerable.Range(0, 500), result.Output.Split(Environment.NewLine,
            StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order());
        Output.WriteError("late");
        Assert.Equal(result, output.Finish());
    }

    [Fact]
    public async Task 启动后命令清单复用_多次调用只换输入()
    {
        var (code, _, _) = await Run("help");
        Assert.Equal(0, code);
        var first = new CommandContext(["player", "list"]);
        var second = new CommandContext(["player", "info"]);
        Assert.Same(first.Commands, second.Commands);
        Assert.Same(first.Commands, Commands.All);
        Assert.Same(first.Commands["help"], Commands.Get("HELP"));
        Assert.Null(Commands.Get("no-such-root"));
        Assert.Equal(["player", "list"], first.Args);
        Assert.Equal(["player", "info"], second.Args);
    }
}
