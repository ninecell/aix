using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;
using Aix.Hosting.Builtin;
using Xunit;

namespace Aix.Hosting.Tests;

[Collection(nameof(BootNode))]
public sealed class NodeCommandScopeTests
{
    [Fact]
    public void 框架命令复用当前程序集_节点以外的命令不能执行()
    {
        var assembly = typeof(AdminConsole).Assembly;
        var action = new ActionInfo("List", "", []);
        var command = new CommandInfo("alc", "AlcCommand", "", [action]) { AsmName = assembly.GetName().Name! };
        using var scope = new NodeCommandScope();
        Assert.Same(assembly, scope.Resolve(command));
        var foreign = new CommandInfo("other", "Other", "", [action]) { AsmName = "NotOnThisNode" };
        var error = Assert.Throws<FileLoadException>(() => scope.Resolve(foreign));
        Assert.Equal("Assembly not selected for node: NotOnThisNode", error.Message);
    }

    [Fact]
    public void 请求开始后切换命令表和计划_旧请求继续使用原来的两份内容()
    {
        var first = AssemblyRegistry.Current;
        var commands = Cmd.Commands.Current;
        var original = new NodeAssemblies(first, commands, new HashSet<string> { first.Get("SampleBoot")!.Dll });
        var next = first.Prepare([], ["SampleBoot"]);
        var empty = new HashSet<string>();
        Assert.Throws<InvalidOperationException>(() => new NodeAssemblies(next, commands, empty));
        var replacement = new NodeAssemblies(next,
            new CommandCatalog(next.Id, commands.Roots.Clear()), empty);
        using var old = new NodeCommandScope();
        try
        {
            NodeCommandScope.Register(replacement);
            using var current = new NodeCommandScope();
            Assert.Empty(current.Commands.Roots);
            var probe = Assert.Single(old.Commands.Roots["admin"].Children);
            Assert.Throws<FileLoadException>(() => current.Resolve(probe));
            Assert.NotNull(old.Resolve(probe).GetType(probe.Classname));
        }
        finally { NodeCommandScope.Register(original); }
    }
}
