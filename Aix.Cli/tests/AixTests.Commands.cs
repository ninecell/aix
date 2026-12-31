using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 验证切换程序集集合后仍使用原命令树，并按当前集合加载命令。
// 说明：命令等待期间不应阻止旧集合回收，执行失败也应释放临时加载上下文。
public partial class AixTests
{
    [Fact]
    public async Task 命令声明固定_入口被换成不含原命令类型的版本时仍释放环境()
    {
        if (await TestProcess.Fork(this)) return;
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]).Update([HotDll]);
        ProcessAssemblies.Register(assemblies);
        using var tree = Commands.Scan(assemblies);
        var before = ContextIds();
        var dir = Directory.CreateTempSubdirectory("aix-changed-command-");
        try
        {
            const string name = "SampleHot";
            var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            assembly.DefineDynamicModule(name);
            var file = Path.Combine(dir.FullName, name + ".dll");
            assembly.Save(file);
            Assert.True(ProcessAssemblies.Active.Prepare([file]).TryPublish());
            var error = await Assert.ThrowsAsync<Exception>(() => tree.Execute(new CommandContext(["hot-demo"])));
            Assert.Contains("command class 'SampleHot.Hot' not found", error.Message);
            Assert.True(ExecutedContext(before, name).IsCollectible);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 外部命令不按动作名决定装载位置_成功失败均释放临时环境(bool fail)
    {
        if (await TestProcess.Fork(this, fail.ToString())) return;
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "launch", $"--fail={fail}");
        Assert.Equal(fail ? Command.Error : Command.Ok, code);
        if (fail) Assert.Contains("launch failed", error);
        else Assert.Empty(error);
        var context = ExecutedContext(before, "SampleHot");
        Assert.True(context.IsCollectible);
        Assert.Equal("hot-demo", context.Name);
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("version")]
    public async Task 已在默认环境的命令_不另建执行环境(string name)
    {
        if (await TestProcess.Fork(this, name)) return;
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
    public async Task 切换进程集合后继续使用同一棵命令树()
    {
        if (await TestProcess.Fork(this)) return;
        var first = Assemblies.Scan([AppContext.BaseDirectory]);
        ProcessAssemblies.Register(first);
        using var tree = Commands.Scan(first);
        var command = Commands.GetInfo("BARE");
        Assert.NotNull(command);
        Assert.True(ProcessAssemblies.Active.Prepare([]).TryPublish());
        Assert.Same(command, Commands.GetInfo("bare"));
        Assert.Equal(Command.Ok, await tree.Execute(new CommandContext(["bare"])));
    }

    [Fact]
    public async Task 切换进程版本后_命令还在运行也能回收旧程序集集合()
    {
        if (await TestProcess.Fork(this)) return;
        var stop = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        WeakReference? old = null;
        Assemblies? published = null;
        Fixtures.Startup.Start = ctx =>
        {
            var first = Assemblies.Current;
            var command = Commands.GetInfo(ctx.Args[0]);
            Assert.NotNull(command);
            old = new WeakReference(first);
            Assert.True(ProcessAssemblies.Active.Prepare([]).TryPublish());
            published = Assemblies.Current;
            Assert.Same(command, Commands.GetInfo(ctx.Args[0]));
            return stop.Task;
        };

        var running = Run("startup");
        int code;
        try
        {
            // 必须在命令返回前检查回收结果，才能发现异步等待期间仍被引用的旧集合。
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
        Assert.Same(published, Assemblies.Current);
        Assert.Throws<InvalidOperationException>(() => Commands.GetInfo("startup"));
    }

    [Fact]
    public async Task 命令失败不清空当前版本_再次启动不能覆盖已有版本()
    {
        if (await TestProcess.Fork(this)) return;
        Assert.Equal(Command.Error, (await Run("ctor-boom", "Run")).ExitCode);
        var first = Assemblies.Current;
        Assert.NotEmpty(first);
        Assert.Throws<InvalidOperationException>(() => Commands.GetInfo("help"));
        var result = await Run("help");
        Assert.Equal(Command.Error, result.ExitCode);
        Assert.Contains("already initialized", result.Stderr);
        Assert.Same(first, Assemblies.Current);
    }

    [Fact]
    public void 空命令树重复释放旧登记不影响新运行()
    {
        var empty = Assemblies.FromFiles([]);
        using var first = Commands.Scan(empty);
        first.Dispose();
        using var second = Commands.Scan(empty);
        first.Dispose();
        Assert.Empty(Commands.All());
    }

    [Fact]
    public void 扫描失败不留下部分命令_结束后可以再次启动()
    {
        var source = Assemblies.Scan([AppContext.BaseDirectory]);
        var broken = source.Update([BrokenSample.DllPath]);
        Assert.Throws<AlcException>(() => Commands.Scan(broken));
        Assert.Throws<InvalidOperationException>(() => Commands.GetInfo("help"));
        using var first = Commands.Scan(source);
        Assert.NotNull(Commands.GetInfo("HELP"));
        first.Dispose();
        using var second = Commands.Scan(source);
        first.Dispose();
        Assert.NotNull(Commands.GetInfo("help"));
    }
}
