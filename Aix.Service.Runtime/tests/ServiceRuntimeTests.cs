using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Core;
using Xunit;

namespace Aix.Service.Runtime.Tests;

// 检查服务实现的版本隔离和加载失败后的资源清理。
public sealed class ServiceRuntimeTests
{
    // 提供两次加载共用的服务上下文，不需要实际启动 Actor。
    private sealed class Context : IServiceContext
    {
        public IServiceIdentity Identity { get; } = new ServiceIdentity("test.agent", "17");
        public IServiceReference Self => throw new NotSupportedException();
    }

    [ServiceDescriptorAttribute("test.agent")]
    public sealed class Probe : Service;

    // 为版本切换测试创建服务定义，让各版本共用同一个 Probe 类型。
    private static ServiceDefinition Definition()
    {
        var plan = AssemblyPlan.FromFiles([], AssemblyExport.FromDefault(typeof(Probe).Assembly));
        return new ServiceDefinition(ServiceDescriptor.Resolve<Probe>(), plan);
    }

    [Fact]
    public void 保留服务环境诊断记录不阻止运行时所在的宿主回收()
    {
        var (host, info) = UnloadHost();
        for (var i = 0; i < 15 && host.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(host.IsAlive);
        GC.KeepAlive(info);
    }

    // 在可回收的上下文中单独加载服务运行时，返回该上下文的弱引用和服务的诊断快照。
    // 说明：快照来自共享的 Aix.Alc 程序集。保留它不应阻止加载运行时的上下文被回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Host, ContextInfo Info) UnloadHost()
    {
        var host = new AssemblyLoadContext("runtime", isCollectible: true);
        try
        {
            var runtime = host.LoadFromAssemblyPath(typeof(ServiceRegistry).Assembly.Location);
            var registry = runtime.GetType(typeof(ServiceRegistry).FullName!, true)!;
            var version = runtime.GetType(typeof(ServiceVersion).FullName!, true)!;
            var create = registry.GetMethod("CreateContext", BindingFlags.Static | BindingFlags.NonPublic)!;
            using var context = Assert.IsType<AssemblyContext>(create.Invoke(null,
                [AssemblyPlan.FromFiles([]), "agent", Activator.CreateInstance(version, [17L, 1L, null])]));
            return (new WeakReference(host, true), context.Snapshot());
        }
        finally { host.Unload(); }
    }

    [Fact]
    public async Task 两个候选并发接替同一实例只有一个成功()
    {
        var definition = Definition();
        var context = new Context();
        using var original = ServiceRuntime.Create(definition, context, 17, 1);
        using var unrelated = ServiceRuntime.Create(definition, new Context(), 18, 1);
        using var left = original.Prepare(definition, context, 2);
        using var right = original.Prepare(definition, context, 3);
        Assert.Throws<InvalidOperationException>(() => original.Prepare(definition, context, 1));
        Assert.Throws<InvalidOperationException>(() => left.Prepare(definition, context, 4));
        Assert.Throws<InvalidOperationException>(() => left.Replace(unrelated));

        var errors = await Task.WhenAll(new[] { left, right }.Select(candidate =>
            Task.Run(() => Record.Exception(() => candidate.Replace(original)))));
        Assert.IsType<InvalidOperationException>(Assert.Single(errors, e => e is not null));
        var winner = errors[0] is null ? left : right;
        var info = Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(winner.ContextId));
        var version = Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(info));
        Assert.False(version.IsCandidate);
        Assert.Equal(17, version.InstanceId);
        Assert.Equal(original.ContextId, version.ReplacesId);
        Assert.Equal(ContextState.Retiring, ContextRegistry.GetInfo(original.ContextId)?.State);
        Assert.Throws<ObjectDisposedException>(() => ContextRegistry.Acquire(original.ContextId));
        Assert.Equal(ContextState.Active, ContextRegistry.GetInfo(unrelated.ContextId)?.State);
    }

    [Fact]
    public void 候选能装载但只有提交后才能被导出和借用()
    {
        var plan = AssemblyPlan.FromFiles([typeof(IService).Assembly.Location]);
        using var original = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 1));
        using var next = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 2, original.Id));
        var assembly = next.Require("Aix.Core");
        Assert.Same(assembly, next.Get("Aix.Core"));
        Assert.Throws<FileLoadException>(() => next.Export("Aix.Core"));
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromLoaded(assembly));
        Assert.Throws<FileLoadException>(() => ContextRegistry.Acquire(next.Id));
        Assert.Equal(0, next.Snapshot().ActiveAccesses);

        ServiceRegistry.Replace(original, next);
        Assert.Equal(next.Id, AssemblyExport.FromLoaded(assembly).ContextId);
        using var borrower = AssemblyPlan.FromFiles([], next.Export("Aix.Core")).CreateContext("borrower");
        Assert.Same(assembly, borrower.Require("Aix.Core"));
    }

    [Fact]
    public async Task 候选释放与提交竞争_卸载开始时两代的状态已经确定()
    {
        var plan = AssemblyPlan.FromFiles([]);
        for (var i = 0; i < 32; i++)
        {
            using var old = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 1));
            using var next = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 2, old.Id));
            ContextState? previousState = null;
            bool? pending = null;
            next.LoadContext.Unloading += _ =>
            {
                previousState = old.Info.State;
                pending = ServiceRegistry.VersionOf(next.Info)?.IsCandidate;
            };
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var commit = Task.Run(async () =>
            {
                await start.Task;
                return Record.Exception(() => ServiceRegistry.Replace(old, next));
            });
            var cancel = Task.Run(async () => { await start.Task; next.Dispose(); });
            start.SetResult();
            await Task.WhenAll(commit, cancel);
            var error = await commit;
            if (error is not null) Assert.IsType<InvalidOperationException>(error);
            Assert.Equal(error is null ? ContextState.Retiring : ContextState.Active, previousState);
            Assert.Equal(error is not null, pending);
            Assert.Equal(previousState, old.Info.State);
        }
    }

    [Fact]
    public void 已取消的候选不能提交_历史诊断保留代次和来源()
    {
        var definition = Definition();
        var context = new Context();
        using var original = ServiceRuntime.Create(definition, context, 17, 1);
        using var cancelled = original.Prepare(definition, context, 2);
        cancelled.Dispose();
        Assert.Throws<InvalidOperationException>(() => cancelled.Replace(original));
        Assert.Equal(ContextState.Active, ContextRegistry.GetInfo(original.ContextId)?.State);
        var retired = Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(cancelled.ContextId));
        Assert.True(retired.State is ContextState.Unloading or ContextState.Unloaded);
        Assert.Equal(new ServiceVersion(17, 2, original.ContextId), ServiceRegistry.VersionOf(retired));
    }

    // 用同一份程序集文件创建两个版本，区分应当独立的业务类型和应当共享的上下文。
    [Fact]
    public void 同一实例两代入口类型独立_注入同一上下文_失败候选退役()
    {
        var dir = Directory.CreateTempSubdirectory("service-runtime-");
        try
        {
            var name = $"Game{Guid.NewGuid():N}";
            var file = Path.Combine(dir.FullName, name + ".dll");
            var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            var type = builder.DefineDynamicModule(name).DefineType("Game.Agent", TypeAttributes.Public, typeof(Service));
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var ctor = typeof(ServiceDescriptorAttribute).GetConstructor([typeof(string)])!;
            type.SetCustomAttribute(new CustomAttributeBuilder(ctor, ["test.agent"]));
            type.CreateType();
            builder.Save(file);
            var plan = AssemblyPlan.FromFiles([file], AssemblyExport.FromDefault(typeof(Service).Assembly),
                AssemblyExport.FromDefault(typeof(IService).Assembly));
            var descriptor = new ServiceDescriptor { Kind = "test.agent", AssemblyName = name, ClassName = "Game.Agent" };
            var definition = new ServiceDefinition(descriptor, plan);
            var context = new Context();
            using var old = ServiceRuntime.Create(definition, context, 17, 1);
            using var next = ServiceRuntime.Create(definition, context, 17, 2);
            Assert.NotSame(old.Service.GetType(), next.Service.GetType());
            Assert.Same(context, old.Service.Context);
            Assert.Same(context, next.Service.Context);
            Assert.True(AssemblyLoadContext.GetLoadContext(old.Service.GetType().Assembly)!.IsCollectible);
            var info = Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(next.ContextId));
            Assert.Equal(2, ServiceRegistry.VersionOf(info)?.Generation);
            // 第三次加载故意指定不存在的入口，失败后不应留下活动记录，也不能影响第一版。
            var invalid = new ServiceDefinition(descriptor with { ClassName = "Game.Absent" }, plan);
            Assert.Throws<TypeLoadException>(() => ServiceRuntime.Create(invalid, context, 17, 3));
            Assert.DoesNotContain(ContextRegistry.FindByAssembly(name), c =>
                ServiceRegistry.VersionOf(c)?.Generation == 3 && c.State == ContextState.Active);
            Assert.Equal(ContextState.Active, ContextRegistry.GetInfo(old.ContextId)!.State);
        }
        finally { dir.Delete(true); }
    }
}
