using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 验证命令执行时使用匹配的程序集和命令表，并在结束或转交后释放相应资源。
public partial class AixTests
{
    [Fact]
    public async Task 无关程序集和命令碰巧叫Hosting和server_普通动作仍用临时环境且失败释放()
    {
        // 空程序集足以触发命令类解析失败，无需引入服务器实现。
        var dir = Directory.CreateTempSubdirectory("aix-hosting-");
        try
        {
            const string name = "Aix.Hosting";
            var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            assembly.DefineDynamicModule(name);
            assembly.Save(Path.Combine(dir.FullName, name + ".dll"));
            var assemblies = Assemblies.Scan([dir.FullName]);
            var before = ContextIds();
            var cmd = new CommandInfo("server", "Missing.Server", "", [new ActionInfo("Start", "", [])])
                { AsmName = name };
            var commands = new CommandCatalog(assemblies.Id, new Dictionary<string, CommandInfo> { [cmd.Name] = cmd });
            using var lifetime = assemblies.Initialize();
            var ctx = new CommandContext([cmd.Name, "start"], commands);
            Exception error;
            using (var scope = new CommandScope(commands))
                error = await Assert.ThrowsAsync<Exception>(() => Cmd.Runtime.CommandRunner.Execute(ctx, scope.Resolve));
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
    public async Task 外部命令不按动作名决定装载位置_成功失败均释放临时环境(bool fail)
    {
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "launch", $"--fail={fail}");
        Assert.Equal(fail ? Command.Error : Command.Ok, code);
        if (fail) Assert.Contains("launch failed", error);
        else Assert.Empty(error);
        var context = ExecutedContext(before, "SampleHot");
        Assert.Equal(ContextKind.Temporary, context.Kind);
        Assert.Equal("hot-demo", context.Owner);
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("version")]
    public async Task 已在默认环境的命令_不另建执行环境(string name)
    {
        var before = ContextIds();
        var (code, _, error) = await Run(name);
        Assert.Equal(Command.Ok, code);
        Assert.Empty(error);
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
    public async Task 两次扫描的命令清单互不影响_只能搭配各自的程序集执行()
    {
        var first = Assemblies.Scan([AppContext.BaseDirectory]);
        var commands = CommandDiscover.Scan(first);
        var second = Assemblies.FromFiles([]);
        var builtins = CommandDiscover.Scan(second);

        Assert.Equal(second.Id, builtins.Version);
        Assert.Contains("help", builtins.Roots.Keys);
        Assert.False(builtins.Roots.ContainsKey("bare"));
        Assert.True(commands.Roots.ContainsKey("BARE"));
        using var scope = new CommandScope(commands);
        var ctx = new CommandContext(["bare"], commands);
        using (second.Initialize())
        {
            var error = await Assert.ThrowsAsync<Exception>(() => Cmd.Runtime.CommandRunner.Execute(ctx, scope.Resolve));
            Assert.Equal("Command catalog is out of date", error.Message);
        }
        using var lifetime = first.Initialize();
        Assert.Same(commands.Roots, ctx.Commands);
        Assert.Equal(Command.Ok, await Cmd.Runtime.CommandRunner.Execute(ctx, scope.Resolve));
    }

    [Fact]
    public async Task 切换进程版本后_命令还在运行也能回收旧程序集集合()
    {
        var stop = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        WeakReference? old = null;
        Fixtures.Startup.Start = ctx =>
        {
            var first = Assemblies.Current;
            Assert.Equal(first.Id, ctx.Catalog.Version);
            old = new WeakReference(first);
            Assert.True(first.Update([]).TryPublish());
            Assert.NotEqual(ctx.Catalog.Version, Assemblies.Current.Id);
            return stop.Task;
        };

        var running = Run("startup");
        int code;
        try
        {
            // 已经切换到新集合，但命令还在等待结束。
            Assert.False(running.IsCompleted);
            Assert.NotNull(old);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(old.IsAlive);
        }
        finally
        {
            Fixtures.Startup.Start = null;
            stop.SetResult(Command.Ok);
            code = (await running).ExitCode;
        }

        Assert.Equal(Command.Ok, code);
        Assert.Throws<InvalidOperationException>(() => Assemblies.Current);
    }

    [Fact]
    public async Task 命令失败也清理当前版本_不能覆盖其他运行的版本()
    {
        Assert.Equal(Command.Error, (await Run("ctor-boom", "Run")).ExitCode);
        Assert.Throws<InvalidOperationException>(() => Assemblies.Current);
        var first = Assemblies.FromFiles([]);
        using var lifetime = first.Initialize();
        var result = await Run("help");
        Assert.Equal(Command.Error, result.ExitCode);
        Assert.Contains("already initialized", result.Stderr);
        Assert.Same(first, Assemblies.Current);
    }

    [Fact]
    public void 只有显式传入清单的调用才复用扫描结果()
    {
        var commands = CommandDiscover.Scan(Assemblies.FromFiles([]));
        var first = new CommandContext(["player", "list"], commands);
        var second = new CommandContext(["player", "info"], commands);
        Assert.Empty(new CommandContext(["help"]).Commands);
        Assert.Same(commands.Roots, first.Commands);
        Assert.Same(first.Commands, second.Commands);
        Assert.Same(first.Commands["help"], second.Commands["HELP"]);
        Assert.Equal(["player", "list"], first.Args);
        Assert.Equal(["player", "info"], second.Args);
    }
}
