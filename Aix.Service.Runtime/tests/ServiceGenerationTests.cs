using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using Xunit;

namespace Aix.Service.Runtime.Tests;

// 串行执行共用服务登记表的测试，避免一个测试发布的定义覆盖另一个测试的定义。
[CollectionDefinition("Service system", DisableParallelization = true)]
public sealed class ServiceSystemCollection;

// 观察真实服务更新前后的请求结果、实例身份和程序集回收情况。
[Collection("Service system")]
public sealed class ServiceGenerationTests
{
    private const string AssemblyName = "SampleCounter";
    private const string Counter = "sample.counter";
    private const string Caller = "sample.caller";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // 根据样例项目选择计数器版本，并让独立加载的服务共用框架契约。
    private static AssemblyPlan Plan(string project)
    {
        var config = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", project, config, AssemblyName + ".dll"));
        var assemblies = Assemblies.FromFiles([file]);
        return assemblies.Plan(AssemblyName, AssemblyExport.FromDefault(typeof(IService).Assembly),
            AssemblyExport.FromDefault(typeof(Service).Assembly));
    }

    // 查询加载上下文对应的服务版本，不保留运行中的服务对象。
    private static ServiceVersion Version(ContextInfo context) =>
        Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(context));

    // 查找指定服务和版本唯一处于使用状态的加载上下文。
    private static ContextInfo Active(string kind, long generation) => Assert.Single(
        ContextRegistry.FindByAssembly(AssemblyName), c => c.Name == $"{kind}:main" &&
            c.State == ContextState.Active && ServiceRegistry.VersionOf(c) is { IsCandidate: false } version &&
            version.Generation == generation);

    // 更新计数器时保留原调用方和服务引用，通过累计值判断状态是否保留、请求由哪个版本执行。
    [Fact]
    public async Task 跨环境请求回信_取消保留原代_提交由新版处理排队请求_两次退役均可回收()
    {
        var first = Plan("CounterV1");
        var descriptor = new ServiceDescriptor { Kind = Counter, ClassName = "Sample.Counter", AssemblyName = AssemblyName };
        ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor>
        {
            [Counter] = descriptor,
            [Caller] = descriptor with { Kind = Caller, ClassName = "Sample.Caller" }
        }, _ => first);
        await using var system = new ActorSystem();
        var factory = new ServiceFactory(system);
        var counter = Assert.IsType<ServiceReference>(factory.New(new ServiceIdentity(Counter, "main")));
        var caller = Assert.IsType<ServiceReference>(factory.New(new ServiceIdentity(Caller, "main")));
        try
        {
            var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await counter.Request(new InitRequest(), Timeout);
            await caller.Request(new InitRequest { Args = [counter, queued] }, Timeout);
            var original = Active(Counter, 1);
            var source = Active(Caller, 1);
            AssertPrivateMessages(source.Id, original.Id);
            Assert.Equal("3", await Add(caller, "3"));

            var baseline = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(Counter));
            var next = new ServiceDefinition(descriptor, Plan("CounterV2"));
            var cancelled = await Cancel(counter, baseline, next);
            Assert.Same(first, ServiceRegistry.GetDefinition(Counter)?.Plan);
            Assert.Equal("7", await Add(caller, "4"));
            await AssertUnloaded(cancelled);

            var tx = new Transaction();
            var change = counter.Request(new ReloadRequest(baseline, next, tx), Timeout);
            try
            {
                // 让请求在准备完成后、提交前进入邮箱，避免把提交后才发出的请求误当作排队请求。
                Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
                var pending = Add(caller, "5", "signal");
                await queued.Task.WaitAsync(Timeout);
                Assert.False(pending.IsCompleted);
                Assert.Same(first, ServiceRegistry.GetDefinition(Counter)?.Plan);
                tx.Commit();
                Assert.True((await change)?.Ok);
                // 若新版接手并保留原值，结果应为 7 + 5 × 2，而不是旧版算出的 12。
                Assert.Equal("17", await pending);
            }
            finally { tx.Rollback(); }

            Assert.Same(counter, factory.GetReference(counter.Identity));
            Assert.Same(next.Plan, ServiceRegistry.GetDefinition(Counter)?.Plan);
            // 已取消的候选版本占用了序号 2，但不应改变实例编号。
            var current = Active(Counter, 3);
            Assert.Equal(Version(original).InstanceId, Version(current).InstanceId);
            AssertPrivateMessages(source.Id, current.Id);
            await AssertUnloaded(original.Id);
            Assert.Equal("19", await Add(caller, "1"));

            // 用不存在的服务类触发准备失败，确认当前版本还能继续累加。
            var invalid = next with { Descriptor = descriptor with { ClassName = "Sample.Missing" } };
            var failed = new Transaction();
            var attempt = counter.Request(new ReloadRequest(next, invalid, failed), Timeout);
            Assert.False(await failed.ReadyTask.WaitAsync(Timeout));
            var error = await Assert.ThrowsAsync<CallException>(() => attempt);
            Assert.Equal(CallException.Internal, error.Code);
            Assert.Same(next.Plan, ServiceRegistry.GetDefinition(Counter)?.Plan);
            Assert.Equal("21", await Add(caller, "1"));

            // 本次请求使总数变为 -1。即使旧版调用服务无法解码响应，计数器也不应撤销已完成的累加。
            var bad = await Assert.ThrowsAsync<CallException>(() => Add(caller, "-11"));
            Assert.Equal(CallException.BadReply, bad.Code);
            Assert.Equal("1", await Add(caller, "1"));

            // 两个服务来自同一程序集，重建后却应各自使用已发布的版本，只有计数器的增量翻倍。
            await system.Root.StopAsync(caller.Pid);
            await system.Root.StopAsync(counter.Pid);
            counter = Assert.IsType<ServiceReference>(factory.New(counter.Identity));
            caller = Assert.IsType<ServiceReference>(factory.New(caller.Identity));
            await counter.Request(new InitRequest(), Timeout);
            await caller.Request(new InitRequest { Args = [counter, queued] }, Timeout);
            Assert.NotEqual(Version(original).InstanceId, Version(Active(Counter, 1)).InstanceId);
            Assert.Same(first, ServiceRegistry.GetDefinition(Caller)?.Plan);
            Assert.Equal("6", await Add(caller, "3"));
        }
        finally
        {
            await system.Root.StopAsync(caller.Pid);
            await system.Root.StopAsync(counter.Pid);
        }
        Assert.Null(factory.GetReference(counter.Identity));
    }

    // 故意让旧版清理失败，分别观察更新结果、失败记录及重试后的回收状态。
    [Fact]
    public async Task 已提交后旧代卸载失败_新代仍生效_旧代可查可重试()
    {
        var descriptor = new ServiceDescriptor { Kind = Counter, ClassName = "Sample.Counter", AssemblyName = AssemblyName };
        var first = Plan("CounterV1");
        ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor> { [Counter] = descriptor }, _ => first);
        await using var system = new ActorSystem();
        var factory = new ServiceFactory(system);
        var counter = (ServiceReference)factory.New(new ServiceIdentity(Counter, "main"));
        var tx = new Transaction();
        var original = Active(Counter, 1);
        try
        {
            await counter.Request(new InitRequest(), Timeout);
            FailUnload(original.Id);
            var baseline = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(Counter));
            var next = new ServiceDefinition(descriptor, Plan("CounterV2"));
            var change = counter.Request(new ReloadRequest(baseline, next, tx), Timeout);
            Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
            tx.Commit();
            Assert.True((await change)?.Ok);
            Assert.Same(next.Plan, ServiceRegistry.GetDefinition(Counter)?.Plan);
            Assert.Equal(original.Id, Version(Active(Counter, 2)).ReplacesId);
            Assert.Equal(ContextState.UnloadFailed, ContextRegistry.GetInfo(original.Id)?.State);
            Assert.Contains("cleanup failed", ContextRegistry.GetInfo(original.Id)?.UnloadError);
            ContextRegistry.RetryUnload(original.Id);
            await AssertUnloaded(original.Id);
            Assert.Same(counter, factory.GetReference(counter.Identity));
        }
        finally
        {
            tx.Rollback();
            await system.Root.StopAsync(counter.Pid);
        }
    }

    // 让指定上下文在卸载时抛出异常。
    // 说明：禁止内联，避免局部引用在后续回收检查中仍然存活。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FailUnload(long id)
    {
        using var access = ContextRegistry.Acquire(id);
        var loader = AssemblyLoadContext.GetLoadContext(access.Get(AssemblyName)!)!;
        loader.Unloading += _ => throw new InvalidOperationException("cleanup failed");
    }

    // 在新版准备好但尚未提交时取消更新，返回候选上下文编号以检查回收结果。
    private static async Task<long> Cancel(ServiceReference target, ServiceDefinition baseline, ServiceDefinition next)
    {
        var tx = new Transaction();
        var change = target.Request(new ReloadRequest(baseline, next, tx), Timeout);
        long id;
        try
        {
            Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
            var active = Active(Counter, 1);
            var candidate = Assert.Single(ContextRegistry.List(), c => ServiceRegistry.VersionOf(c)?.ReplacesId == active.Id);
            var version = Version(candidate);
            Assert.Equal(ContextState.Active, candidate.State);
            Assert.True(version.IsCandidate);
            Assert.Equal(Version(active).InstanceId, version.InstanceId);
            Assert.Equal(2, version.Generation);
            id = candidate.Id;
        }
        finally { tx.Rollback(); }
        Assert.False((await change)?.Ok);
        return id;
    }

    // 让样例服务 Caller 向计数器发送增量请求，返回总数文本。
    private static async Task<string?> Add(ServiceReference caller, params string[] args) =>
        (await caller.Request(new AdminRequest { Args = args }, Timeout))?.Output;

    // 比较双方实际加载的请求和响应类型，排除意外共享消息类而绕过编解码的情况。
    // 说明：禁止内联，避免类型引用延续到后续回收检查。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AssertPrivateMessages(long caller, long target)
    {
        using var left = ContextRegistry.Acquire(caller);
        using var right = ContextRegistry.Acquire(target);
        var source = left.Get(AssemblyName);
        var destination = right.Get(AssemblyName);
        Assert.NotNull(source);
        Assert.NotNull(destination);
        Assert.NotSame(AssemblyLoadContext.GetLoadContext(source), AssemblyLoadContext.GetLoadContext(destination));
        Assert.NotSame(source.GetType("Sample.Add", true), destination.GetType("Sample.Add", true));
        Assert.NotSame(source.GetType("Sample.Total", true), destination.GetType("Sample.Total", true));
    }

    // 等待指定上下文被实际回收，不能仅凭已发出卸载请求就判定成功。
    private static async Task AssertUnloaded(long id)
    {
        for (var i = 0; i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (ContextRegistry.GetInfo(id)?.State == ContextState.Unloaded) return;
            await Task.Delay(20);
        }
        Assert.Equal(ContextState.Unloaded, ContextRegistry.GetInfo(id)?.State);
    }
}
