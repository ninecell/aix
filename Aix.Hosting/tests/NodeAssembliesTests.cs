using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Hosting.Booting;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查节点装载计划的发布、失效以及内置服务和业务服务对框架程序集的共享。
public sealed class NodeAssembliesTests
{
    [Fact]
    public async Task 文件没有变化也要识别节点入口增删()
    {
        if (await TestProcess.Fork(this)) return;
        var files = Assemblies.Scan([AppContext.BaseDirectory]).Update([Path.GetFullPath(Samples.Boot)]);
        ProcessAssemblies.Register(files);
        new NodeAssemblies(files, []).Start();
        foreach (string[] entries in new string[][] { ["SampleBoot"], [] })
        {
            var update = ProcessAssemblies.Active.Prepare([]);
            Assert.Empty(update.Changes.Affected);
            var pending = NodeAssemblies.Current.Prepare(update, entries);
            Assert.NotNull(pending);
            Assert.Equal("SampleBoot", Assert.Single(pending.ChangedEntries));
            Assert.True(pending.TryPublish());
        }
    }

    [Fact]
    public async Task 停服后拒绝发布_进程仍保留最后发布的集合()
    {
        if (await TestProcess.Fork(this)) return;
        ProcessAssemblies.Register(Assemblies.FromFiles([]));
        var first = new NodeAssemblies(Assemblies.Current, []);
        first.Start();
        var update = ProcessAssemblies.Active.Prepare([]);
        var next = Assert.IsType<NodeAssemblies.Pending>(first.Prepare(update, []));
        Assert.True(next.TryPublish());
        Assert.Same(update.Assemblies, Assemblies.Current);
        Assert.Same(next.Next, NodeAssemblies.Current);
        Assert.False(next.TryPublish());
        var replacement = NodeAssemblies.Current;
        Assert.Null(first.Prepare(ProcessAssemblies.Active.Prepare([]), []));
        Assert.Same(replacement, NodeAssemblies.Current);
        var current = Assemblies.Current;
        var stale = Assert.IsType<NodeAssemblies.Pending>(replacement.Prepare(ProcessAssemblies.Active.Prepare([]), []));
        NodeAssemblies.Stop();
        Assert.False(stale.TryPublish());
        Assert.Same(current, Assemblies.Current);
        Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
        Assert.Throws<InvalidOperationException>(() => replacement.Start());
    }

    [Fact]
    public async Task 构建计划期间重启节点_旧更新不能发布到使用同一集合的新节点()
    {
        if (await TestProcess.Fork(this)) return;
        var initial = Assemblies.FromFiles([]);
        ProcessAssemblies.Register(initial);
        var first = new NodeAssemblies(initial, []);
        var restarted = new NodeAssemblies(initial, []);
        first.Start();
        var preparing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        IEnumerable<string> Entries()
        {
            preparing.SetResult();
            if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            yield break;
        }

        var publishing = Task.Run(() => first.Prepare(ProcessAssemblies.Active.Prepare([]), Entries()));
        await preparing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Same(first, NodeAssemblies.Current);
            NodeAssemblies.Stop();
            restarted.Start();
        }
        finally { resume.Set(); }
        Assert.False(Assert.IsType<NodeAssemblies.Pending>(await publishing).TryPublish());
        Assert.Same(initial, Assemblies.Current);
        Assert.Same(restarted, NodeAssemblies.Current);
    }

    [Fact]
    public async Task 校验后生成计划期间进程已发布_不能用旧结果覆盖新版本()
    {
        if (await TestProcess.Fork(this)) return;
        var initial = Assemblies.FromFiles([]);
        ProcessAssemblies.Register(initial);
        var node = new NodeAssemblies(initial, []);
        node.Start();
        var winner = ProcessAssemblies.Active.Prepare([]);
        IEnumerable<string> Entries()
        {
            Assert.True(winner.TryPublish());
            yield break;
        }

        var stale = node.Prepare(ProcessAssemblies.Active.Prepare([]), Entries());
        Assert.False(Assert.IsType<NodeAssemblies.Pending>(stale).TryPublish());
        Assert.Same(winner.Assemblies, Assemblies.Current);
        Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
    }

    [Fact]
    public async Task 进程单独发布新集合后不能再使用旧节点计划()
    {
        if (await TestProcess.Fork(this)) return;
        var (node, original) = PublishWithoutUpdatingNode();
        Assert.Throws<NodeNotReadyException>(() => NodeAssemblies.Current);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(original.IsAlive);
        Assert.Null(node.Prepare(ProcessAssemblies.Active.Prepare([]), []));

        // 退出此方法后再检查回收，避免测试自身通过 Active 的临时引用保留旧集合。
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (NodeAssemblies, WeakReference) PublishWithoutUpdatingNode()
        {
            var assemblies = Assemblies.FromFiles([]);
            ProcessAssemblies.Register(assemblies);
            var node = new NodeAssemblies(assemblies, []);
            node.Start();
            Assert.True(ProcessAssemblies.Active.Prepare([]).TryPublish());
            return (node, new WeakReference(assemblies));
        }
    }

    [Fact]
    public void 节点只借用指定契约_内置服务与业务环境复用同一份Hosting()
    {
        // 测试进程已在默认上下文加载 Aix.Hosting，另加载一份才能区分节点实际使用的实例。
        var hosting = typeof(NodeAssemblies).Assembly;
        // 不显式共享装载器，验证节点仍会解析到默认环境中的同一份 Aix.Alc。
        var references = hosting.GetReferencedAssemblies().Where(name => name.Name != "Aix.Alc")
            .Select(Assembly.Load).Select(AssemblyExport.FromDefault).ToArray();
        var plan = AssemblyPlan.FromFiles([hosting.Location], references);
        using var context = plan.CreateContext("server");
        var entry = context.RequireFile(hosting.Location);
        var alc = typeof(Assemblies).Assembly;
        Assert.Same(alc, context.LoadContext.LoadFromAssemblyName(alc.GetName()));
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
