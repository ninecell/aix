using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Hosting.Booting;
using Xunit;

namespace Aix.Hosting.Tests;

public sealed class NodeAssembliesTests
{
    [Fact]
    public void 节点准备装载计划时_临时环境原地转共享_内置服务借用同一份Hosting()
    {
        // 测试进程的 Hosting 在 Default，另装一份模拟从外部命令进入节点的情形。
        var hosting = typeof(NodeAssemblies).Assembly;
        var references = hosting.GetReferencedAssemblies().Select(Assembly.Load).ToArray();
        var plan = AssemblyPlan.FromFiles([hosting.Location], references);
        using var context = ContextRegistry.CreateTemporary("server", plan);
        var entry = context.Require(hosting.Location);
        Assert.Equal(ContextKind.Temporary, context.Kind);
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(entry));

        var type = entry.GetType(typeof(NodeAssemblies).FullName!, throwOnError: true)!;
        var registry = AssemblyRegistry.FromFiles([]);
        var commands = Cmd.Commands.Current with { Version = registry.Id };
        var node = Activator.CreateInstance(type, BindingFlags.NonPublic | BindingFlags.Instance,
            null, [registry, commands, new HashSet<string>()], null);
        Assert.Equal(ContextKind.Shared, context.Kind);
        var method = type.GetMethod(nameof(NodeAssemblies.ForService), BindingFlags.NonPublic | BindingFlags.Instance)!;
        var builtin = Assert.IsType<AssemblyPlan>(method.Invoke(node, [entry.GetName().Name]));
        using var service = ContextRegistry.CreateService("builtin", 1, 1, builtin);
        Assert.Same(entry, service.LoadFromAssemblyName(entry.GetName()));
        Assert.Equal(context.Id, ContextRegistry.GetInfo(service.Id)!.SharedId);
    }
}
