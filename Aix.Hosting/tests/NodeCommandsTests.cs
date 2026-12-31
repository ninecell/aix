using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;
using Aix.Hosting.Builtin;
using Xunit;

namespace Aix.Hosting.Tests;

// 验证同一棵命令子树复用命令声明，并为每次请求选择当前的节点装载计划。
[Collection(nameof(BootNode))]
public sealed class NodeCommandsTests(BootNode node)
{
    // 用管理控制台实际的加载器执行同一棵子树，单独验证节点换版和命令环境的释放。
    private static readonly CommandLoader LoadCommand = typeof(AdminConsole)
        .GetMethod("LoadCommand", BindingFlags.NonPublic | BindingFlags.Static)?
        .CreateDelegate<CommandLoader>() ?? throw new MissingMethodException(nameof(AdminConsole), "LoadCommand");

    private readonly CommandTree _commands = Cmd.Commands.Get("admin");

    private static CommandContext Input(params string[] args) => new(args, LoadCommand);

    private static void PublishUpdate(string[] files, string[] entries, string[] expected, string[]? removed = null)
    {
        var node = NodeAssemblies.Current;
        var update = ProcessAssemblies.Active.Prepare(files, removed);
        var pending = node.Prepare(update, entries);
        Assert.NotNull(pending);
        Assert.True(pending.ChangedEntries.SetEquals(expected));
        Assert.True(pending.TryPublish());
    }

    [Fact]
    public async Task 框架命令复用当前程序集_节点以外的命令不能执行()
    {
        var before = ContextRegistry.List().Select(c => c.Id).ToHashSet();
        using var output = new StringWriter();
        Assert.Equal(Command.Ok, await _commands.Execute(new CommandContext(["alc", "list"], LoadCommand) { Output = output }));
        Assert.Contains("Default Active", output.ToString());
        Assert.DoesNotContain(ContextRegistry.List(), c => !before.Contains(c.Id));

        await Assert.ThrowsAsync<UsageException>(() => _commands.Execute(Input("server", "start")));
        await Assert.ThrowsAsync<UsageException>(() => _commands.Execute(Input("list")));
    }

    [Fact]
    public async Task 执行中换版_保留调用上下文也能回收旧入口计划()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CommandContext? retained = null;
        AppContext.SetData("SampleBoot.Started", started);
        AppContext.SetData("SampleBoot.Release", release);
        AppContext.SetData("SampleBoot.Capture", (Action<CommandContext>)(ctx => retained = ctx));
        try
        {
            var oldPlan = await SwitchDuringCommand(started.Task, release);
            Assert.NotNull(retained);
            for (var i = 0; i < 10 && oldPlan.IsAlive; i++)
            {
                await Task.Yield();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            Assert.False(oldPlan.IsAlive);
            Assert.Equal(["probe", "hold"], retained.Args);
            Assert.NotNull(Cmd.Commands.Get("admin"));
        }
        finally
        {
            release.TrySetResult();
            AppContext.SetData("SampleBoot.Capture", null);
            AppContext.SetData("SampleBoot.Started", null);
            AppContext.SetData("SampleBoot.Release", null);
        }
    }

    // 在命令执行期间切换节点装载计划，返回指向切换前入口计划的弱引用。
    // 说明：先单独发布一次，让待检查的计划不被节点启动时创建的服务引用。
    private async Task<WeakReference> SwitchDuringCommand(Task started, TaskCompletionSource release)
    {
        NodeAssemblies Publish()
        {
            PublishUpdate([], ["SampleBoot"], []);
            return NodeAssemblies.Current;
        }

        var first = Publish();
        var plan = new WeakReference(first.Get("SampleBoot"));
        using var output = new StringWriter();
        var before = ContextRegistry.List().Select(c => c.Id).ToHashSet();
        var ctx = new CommandContext(["probe", "hold"], LoadCommand) { Output = output, Error = TextWriter.Null };
        var running = _commands.Execute(ctx);
        try
        {
            await started.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotSame(first, Publish());
            Assert.False(running.IsCompleted);
            Assert.Single(ContextRegistry.List(), c => !before.Contains(c.Id) &&
                c.Name == "admin probe" && c.State == ContextState.Active);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(7, await running);
        Assert.Equal("hold", output.ToString());
        return plan;
    }

    [Fact]
    public async Task 同一子树复用命令声明_每次调用检查当前节点允许的入口()
    {
        // 测试节点的初始集合包含 SampleBoot，保留其路径以便测试结束时恢复。
        var file = node.Assemblies.Get("SampleBoot")!.Dll;
        var probe = Cmd.Commands.Get("admin").Get("probe");
        Assert.NotNull(probe);
        PublishUpdate([], [], ["SampleBoot"], ["SampleBoot"]);
        try
        {
            Assert.Same(probe, Cmd.Commands.Get("ADMIN").Get("PROBE"));
            var error = await Assert.ThrowsAsync<FileLoadException>(() => _commands.Execute(Input("probe")));
            Assert.Equal("Assembly not selected for node: SampleBoot", error.Message);
        }
        finally
        {
            PublishUpdate([file], ["SampleBoot"], ["SampleBoot"]);
        }

        using var output = new StringWriter();
        var ctx = new CommandContext(["PROBE", "restored"], LoadCommand) { Output = output, Error = TextWriter.Null };
        Assert.Equal(7, await _commands.Execute(ctx));
        Assert.Equal("restored", output.ToString());
    }
}
