using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Hosting.Booting;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查节点装载计划的发布、失效以及内置服务和业务服务对框架程序集的共享。
public sealed class NodeAssembliesTests
{
    [Fact]
    public void 停服后拒绝发布_再次使用原集合启动时没有遗留节点()
    {
        static NodeAssemblies Node(Assemblies source) => new(source, []);

        var first = Assemblies.FromFiles([]);
        using (ProcessAssemblies.Register(first))
        {
            Node(first).Start();
            var next = ProcessAssemblies.Prepare([]);
            var stale = ProcessAssemblies.Prepare([]);
            try
            {
                Assert.True(NodeAssemblies.TryPublish(next, []));
                var replacement = NodeAssemblies.Current;
                Assert.False(NodeAssemblies.TryPublish(stale, []));
                Assert.Same(replacement, NodeAssemblies.Current);
            }
            finally { NodeAssemblies.Stop(); }

            Assert.False(NodeAssemblies.TryPublish(ProcessAssemblies.Prepare([]), []));
            Assert.Same(next.Assemblies, Assemblies.Current);
            Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
        }

        using var registration = ProcessAssemblies.Register(first);
        Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
        var restarted = Node(first);
        restarted.Start();
        try { Assert.Same(restarted, NodeAssemblies.Current); }
        finally { NodeAssemblies.Stop(); }
    }

    [Fact]
    public void 进程单独发布新集合后不能再使用旧节点计划()
    {
        var assemblies = Assemblies.FromFiles([]);
        using var registration = ProcessAssemblies.Register(assemblies);
        new NodeAssemblies(assemblies, []).Start();
        try
        {
            Assert.True(ProcessAssemblies.Prepare([]).TryPublish());
            Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
        }
        finally { NodeAssemblies.Stop(); }
    }

    [Fact]
    public void 节点只借用指定契约_内置服务与业务环境复用同一份Hosting()
    {
        // 测试进程已在默认上下文加载 Aix.Hosting，另加载一份才能区分节点实际使用的实例。
        var hosting = typeof(NodeAssemblies).Assembly;
        var references = hosting.GetReferencedAssemblies().Select(Assembly.Load).Select(AssemblySource.FromDefault).ToArray();
        var plan = AssemblyPlan.FromFiles([hosting.Location], references);
        using var context = plan.CreateContext("server");
        var entry = context.RequireFile(hosting.Location);
        var id = context.Id;
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(entry));

        // 同一程序集中的 NodeAssemblies 必有完整类型名，查找失败时会直接抛出异常。
        var type = entry.GetType(typeof(NodeAssemblies).FullName!, throwOnError: true)!;
        Assert.DoesNotContain(entry.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key == "Aix.SharedContract");
        var file = Path.GetFullPath(Samples.Boot);
        var assemblies = Assemblies.FromFiles([file]);
        var node = Activator.CreateInstance(type, BindingFlags.NonPublic | BindingFlags.Instance,
            null, [assemblies, new[] { "SampleBoot" }], null);
        Assert.Equal(id, context.Id);
        Assert.Equal("server", context.Name);
        Assert.Equal(ContextState.Active, context.Info.State);
        // ForService 是 NodeAssemblies 声明的非公开实例方法。
        var method = type.GetMethod(nameof(NodeAssemblies.ForService), BindingFlags.NonPublic | BindingFlags.Instance)!;
        var builtin = Assert.IsType<AssemblyPlan>(method.Invoke(node, [entry.GetName().Name]));
        using var service = builtin.CreateContext("builtin");
        Assert.Same(entry, service.Require(Assert.IsType<string>(entry.GetName().Name)));
        // service 尚未释放，登记表中应能查到对应的加载上下文。
        Assert.Equal(context.Id, ContextRegistry.GetInfo(service.Id)!.SharedId);

        // 只检查共享列表无法发现类型解析错误，必须从实际加载的业务程序集读取字段类型。
        var business = Assert.IsType<AssemblyPlan>(method.Invoke(node, ["SampleBoot"]));
        using var child = business.CreateContext("business");
        var sample = child.RequireFile(file);
        // 示例程序集定义了 Contracts 类型及其公开的 Logger 方法。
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
