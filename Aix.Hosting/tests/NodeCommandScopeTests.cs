using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;
using Aix.Hosting.Builtin;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查每次管理请求能否使用同一版本的命令目录和程序集加载方案。
[Collection(nameof(BootNode))]
public sealed class NodeCommandScopeTests(BootNode node)
{
    [Fact]
    public void 框架命令复用当前程序集_节点以外的命令不能执行()
    {
        var assembly = typeof(AdminConsole).Assembly;
        var action = new ActionInfo("List", "", []);
        // 管理控制台来自已命名的 Aix.Hosting 程序集。
        var command = new CommandInfo("alc", "AlcCommand", "", [action]) { AsmName = assembly.GetName().Name! };
        using var scope = new NodeCommandScope();
        Assert.Same(assembly, scope.Resolve(command));
        var foreign = new CommandInfo("other", "Other", "", [action]) { AsmName = "NotOnThisNode" };
        var error = Assert.Throws<FileLoadException>(() => scope.Resolve(foreign));
        Assert.Equal("Assembly not selected for node: NotOnThisNode", error.Message);
    }

    [Fact]
    public async Task 请求开始后切换命令表和计划_旧请求继续使用原来的两份内容()
    {
        using var old = new NodeCommandScope();
        var first = Assemblies.Current;
        var commands = old.Commands;
        var file = node.Assemblies.Get("SampleBoot")!.Dll;
        Assert.Equal(first.Id, commands.Version);
        // 移除示例程序集后，新请求不应再找到示例命令，但已开始的请求仍能执行它。
        var next = first.Update([], ["SampleBoot"]);
        var empty = new HashSet<string>();
        Assert.Throws<InvalidOperationException>(() => new NodeAssemblies(next, commands, empty));
        var replacement = new NodeAssemblies(next,
            new CommandCatalog(next.Id, commands.Roots.Clear()), empty);
        try
        {
            Assert.True(replacement.TryPublish());
            Assert.Same(next, Assemblies.Current);
            Assert.Same(replacement, NodeAssemblies.Current);
            await Task.Yield();
            using var current = new NodeCommandScope();
            Assert.Empty(current.Commands.Roots);
            var probe = Assert.Single(old.Commands.Roots["admin"].Children);
            Assert.Throws<FileLoadException>(() => current.Resolve(probe));
            Assert.NotNull(old.Resolve(probe).GetType(probe.Classname));
        }
        finally
        {
            if (Assemblies.Current == next)
            {
                var restored = next.Update([file]);
                var catalog = new CommandCatalog(restored.Id, commands.Roots);
                Assert.True(new NodeAssemblies(restored, catalog, new HashSet<string> { file }).TryPublish());
            }
        }
    }
}
