using System.Collections.Immutable;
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
        using var context = plan.CreateContext("server");
        var entry = context.RequireFile(hosting.Location);
        Assert.Equal(ContextKind.Temporary, context.Kind);
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(entry));

        var type = entry.GetType(typeof(NodeAssemblies).FullName!, throwOnError: true)!;
        Assert.DoesNotContain(entry.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key == "Aix.SharedContract");
        var file = Path.GetFullPath(Samples.Boot);
        var assemblies = Assemblies.FromFiles([file]);
        var commands = new Cmd.CommandCatalog(assemblies.Id, ImmutableDictionary<string, Cmd.CommandInfo>.Empty);
        var node = Activator.CreateInstance(type, BindingFlags.NonPublic | BindingFlags.Instance,
            null, [assemblies, commands, new HashSet<string> { file }], null);
        Assert.Equal(ContextKind.Shared, context.Kind);
        var method = type.GetMethod(nameof(NodeAssemblies.ForService), BindingFlags.NonPublic | BindingFlags.Instance)!;
        var builtin = Assert.IsType<AssemblyPlan>(method.Invoke(node, [entry.GetName().Name]));
        using var service = ContextRegistry.CreateService("builtin", 1, 1, builtin);
        Assert.Same(entry, service.Require(Assert.IsType<string>(entry.GetName().Name)));
        Assert.Equal(context.Id, ContextRegistry.GetInfo(service.Id)!.SharedId);

        // 通过实际入口计划解析，漏掉一个契约就不能再得到对应的宿主类型。
        var business = Assert.IsType<AssemblyPlan>(method.Invoke(node, ["SampleBoot"]));
        using var child = ContextRegistry.CreateService("business", 2, 1, business);
        var sample = child.RequireFile(file);
        var contracts = sample.GetType("SampleBoot.Contracts", true)!;
        var logger = contracts.GetMethod("Logger")!;
        Assert.Same(typeof(Microsoft.Extensions.Logging.ILogger), logger.ReturnType);
        Assert.Same(Logging.LoggerFactory.Create("sample"), logger.Invoke(null, null));
        var fields = contracts.GetFields();
        var actual = fields.Select(f => f.FieldType.Assembly).ToArray();
        Assembly[] expected = [entry, typeof(Cmd.Command).Assembly, typeof(Conf.Section).Assembly,
            typeof(Core.IService).Assembly, typeof(Http.HttpRequest).Assembly, typeof(Service.Service).Assembly];
        Assert.Equal(expected.Length, actual.Length);
        Assert.All(expected, assembly => Assert.Contains(actual, item => ReferenceEquals(assembly, item)));
        Assert.Same(child.LoadContext, AssemblyLoadContext.GetLoadContext(sample));
    }
}
