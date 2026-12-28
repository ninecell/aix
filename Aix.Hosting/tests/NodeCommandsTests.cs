using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;
using Xunit;

namespace Aix.Hosting.Tests;

// 验证同一棵命令子树复用命令声明，并为每次请求选择当前的节点装载计划。
[Collection(nameof(BootNode))]
public sealed class NodeCommandsTests(BootNode node)
{
    private readonly CommandTree _commands = Cmd.Commands.Get("admin");

    private static CommandContext Input(params string[] args) => new(args, NodeAssemblies.LoadCommand);

    [Fact]
    public async Task 框架命令复用当前程序集_节点以外的命令不能执行()
    {
        var before = ContextRegistry.List().Select(c => c.Id).ToHashSet();
        using var output = new StringWriter();
        Assert.Equal(Command.Ok, await _commands.Execute(new CommandContext(["alc", "list"], NodeAssemblies.LoadCommand) { Output = output }));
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

    // 单独发布两次，避免启动时创建的服务也在使用待检查的入口计划。
    private async Task<WeakReference> SwitchDuringCommand(Task started, TaskCompletionSource release)
    {
        var files = new HashSet<string> { Assemblies.Current.Get("SampleBoot")!.Dll };
        NodeAssemblies Publish()
        {
            var next = Assemblies.Current.Update([]);
            var node = new NodeAssemblies(next, files);
            Assert.True(node.TryPublish());
            return node;
        }

        var first = Publish();
        var plan = new WeakReference(first.Get("SampleBoot"));
        using var output = new StringWriter();
        var before = ContextRegistry.List().Select(c => c.Id).ToHashSet();
        var ctx = new CommandContext(["probe", "hold"], NodeAssemblies.LoadCommand) { Output = output, Error = TextWriter.Null };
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
        var first = Assemblies.Current;
        var file = node.Assemblies.Get("SampleBoot")!.Dll;
        var probe = Cmd.Commands.Get("admin").Get("probe");
        Assert.NotNull(probe);
        var next = first.Update([], ["SampleBoot"]);
        var replacement = new NodeAssemblies(next, new HashSet<string>());
        try
        {
            Assert.True(replacement.TryPublish());
            Assert.Same(probe, Cmd.Commands.Get("ADMIN").Get("PROBE"));
            var error = await Assert.ThrowsAsync<FileLoadException>(() => _commands.Execute(Input("probe")));
            Assert.Equal("Assembly not selected for node: SampleBoot", error.Message);
        }
        finally
        {
            if (Assemblies.Current == next)
            {
                var restored = next.Update([file]);
                Assert.True(new NodeAssemblies(restored, new HashSet<string> { file }).TryPublish());
            }
        }

        using var output = new StringWriter();
        var ctx = new CommandContext(["PROBE", "restored"], NodeAssemblies.LoadCommand) { Output = output, Error = TextWriter.Null };
        Assert.Equal(7, await _commands.Execute(ctx));
        Assert.Equal("restored", output.ToString());
    }
}
