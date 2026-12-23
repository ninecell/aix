using System.Reflection;
using Aix.Cmd;
using Aix.Hosting.Builtin;
using Aix.Hosting.Commands;
using Xunit;

namespace Aix.Hosting.Tests;

public sealed class NodeCommandScopeTests
{
    [Fact]
    public void 框架命令复用宿主_节点以外的命令不能执行()
    {
        var assembly = typeof(AdminConsole).Assembly;
        var action = new ActionInfo("List", "", []);
        var command = new CommandInfo("alc", "AlcCommand", "", [action]) { AsmName = assembly.GetName().Name! };
        using var scope = new NodeCommandScope();
        Assert.Same(assembly, scope.Resolve(command, action));
        var foreign = new CommandInfo("other", "Other", "", [action]) { AsmName = "NotOnThisNode" };
        Assert.ThrowsAny<Exception>(() => scope.Resolve(foreign, action));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 管理端在复用宿主或装载业务命令之前拒绝启动动作(bool builtin)
    {
        var action = new ActionInfo("Launch", "", []) { Host = true };
        var command = new CommandInfo("other", "Other", "", [action])
            { AsmName = builtin ? typeof(AdminConsole).Assembly.GetName().Name! : "NotOnThisNode" };
        using var scope = new NodeCommandScope();
        var error = Assert.Throws<UsageException>(() => scope.Resolve(command, action));
        Assert.Contains("host action", error.Message);
    }

    [Fact]
    public void 宿主程序集只有启动节点的动作标注Host()
    {
        var methods = typeof(Server).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        var host = Assert.Single(methods, m => m.GetCustomAttribute<ActionAttribute>()?.Host == true);
        Assert.Equal(typeof(Server).GetMethod(nameof(Server.Start)), host);
    }
}
