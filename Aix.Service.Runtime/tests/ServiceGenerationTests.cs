using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using Xunit;

namespace Aix.Service.Runtime.Tests;

[CollectionDefinition("Service system", DisableParallelization = true)]
public sealed class ServiceSystemCollection;

[Collection("Service system")]
public sealed class ServiceGenerationTests
{
    private const string AssemblyName = "SampleCounter";
    private const string Counter = "sample.counter";
    private const string Caller = "sample.caller";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static AssemblyPlan Plan(string project)
    {
        var config = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", project, config, AssemblyName + ".dll"));
        var registry = AssemblyRegistry.FromFiles([file]);
        return AssemblyPlan.FromSnapshot(registry, [file], typeof(IService).Assembly, typeof(Service).Assembly);
    }

    private static ContextInfo Active(string kind, long generation) => Assert.Single(
        ContextRegistry.FindByAssembly(AssemblyName), c => c.Owner == $"{kind}:main" &&
            c.Generation == generation && c.State == ContextState.Active);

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
            Assert.Same(first, ServiceRegistry.GetDefinition(Counter)?.Assemblies);
            Assert.Equal("7", await Add(caller, "4"));
            await AssertUnloaded(cancelled);

            var tx = new Transaction();
            var change = counter.Request(new ReloadRequest(baseline, next, tx), Timeout);
            try
            {
                Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
                var pending = Add(caller, "5", "signal");
                await queued.Task.WaitAsync(Timeout);
                Assert.False(pending.IsCompleted);
                Assert.Same(first, ServiceRegistry.GetDefinition(Counter)?.Assemblies);
                tx.Commit();
                Assert.True((await change)?.Ok);
                Assert.Equal("17", await pending);
            }
            finally { tx.Rollback(); }

            Assert.Same(counter, factory.GetReference(counter.Identity));
            Assert.Same(next.Assemblies, ServiceRegistry.GetDefinition(Counter)?.Assemblies);
            var current = Active(Counter, 3);
            Assert.Equal(original.InstanceId, current.InstanceId);
            AssertPrivateMessages(source.Id, current.Id);
            await AssertUnloaded(original.Id);
            Assert.Equal("19", await Add(caller, "1"));

            var invalid = next with { Descriptor = descriptor with { ClassName = "Sample.Missing" } };
            var failed = new Transaction();
            var attempt = counter.Request(new ReloadRequest(next, invalid, failed), Timeout);
            Assert.False(await failed.ReadyTask.WaitAsync(Timeout));
            var error = await Assert.ThrowsAsync<CallException>(() => attempt);
            Assert.Equal(CallException.Internal, error.Code);
            Assert.Same(next.Assemblies, ServiceRegistry.GetDefinition(Counter)?.Assemblies);
            Assert.Equal("21", await Add(caller, "1"));

            // 新版发出旧调用方不认识的回信。调用失败不意味着对方没有执行。
            var bad = await Assert.ThrowsAsync<CallException>(() => Add(caller, "-11"));
            Assert.Equal(CallException.BadReply, bad.Code);
            Assert.Equal("1", await Add(caller, "1"));

            // 同一程序集里的两个服务重建时仍各用自己的定义，只有计数器换成了第二版。
            await system.Root.StopAsync(caller.Pid);
            await system.Root.StopAsync(counter.Pid);
            counter = Assert.IsType<ServiceReference>(factory.New(counter.Identity));
            caller = Assert.IsType<ServiceReference>(factory.New(caller.Identity));
            await counter.Request(new InitRequest(), Timeout);
            await caller.Request(new InitRequest { Args = [counter, queued] }, Timeout);
            Assert.NotEqual(original.InstanceId, Active(Counter, 1).InstanceId);
            Assert.Same(first, ServiceRegistry.GetDefinition(Caller)?.Assemblies);
            Assert.Equal("6", await Add(caller, "3"));
        }
        finally
        {
            await system.Root.StopAsync(caller.Pid);
            await system.Root.StopAsync(counter.Pid);
        }
        Assert.Null(factory.GetReference(counter.Identity));
    }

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
            Assert.Same(next.Assemblies, ServiceRegistry.GetDefinition(Counter)?.Assemblies);
            Assert.Equal(original.Id, Active(Counter, 2).ReplacesId);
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FailUnload(long id)
    {
        using var access = ContextRegistry.Acquire(id);
        var loader = AssemblyLoadContext.GetLoadContext(access.Get(AssemblyName)!)!;
        loader.Unloading += _ => throw new InvalidOperationException("cleanup failed");
    }

    private static async Task<long> Cancel(ServiceReference target, ServiceDefinition baseline, ServiceDefinition next)
    {
        var tx = new Transaction();
        var change = target.Request(new ReloadRequest(baseline, next, tx), Timeout);
        long id;
        try
        {
            Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
            var active = Active(Counter, 1);
            var candidate = Assert.Single(ContextRegistry.List(), c => c.ReplacesId == active.Id);
            Assert.Equal(ContextState.Candidate, candidate.State);
            Assert.Equal(active.InstanceId, candidate.InstanceId);
            Assert.Equal(2, candidate.Generation);
            id = candidate.Id;
        }
        finally { tx.Rollback(); }
        Assert.False((await change)?.Ok);
        return id;
    }

    private static async Task<string?> Add(ServiceReference caller, params string[] args) =>
        (await caller.Request(new AdminRequest { Args = args }, Timeout))?.Output;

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
