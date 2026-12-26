using Aix.Alc;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using Xunit;

namespace Aix.Service.Runtime.Tests;

[Collection("Service system")]
public sealed class ServiceActorTests
{
    private const string Kind = "test.lifecycle";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly AssemblyPlan Plan = AssemblyPlan.FromFiles([], typeof(Probe).Assembly);

    [ServiceDescriptorAttribute(Kind)]
    public sealed class Probe : Service
    {
        internal static Action? Construct;
        internal static TaskCompletionSource<string> Event = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _stops;

        public Probe() => Construct?.Invoke();

        public override Task<InitResponse> Init(InitRequest req) => Task.FromResult(new InitResponse(req.Args.Length == 0));

        public override Task<Response?> Start(StartRequest request)
        {
            Event.TrySetResult("start");
            return base.Start(request);
        }

        public override Task<StopResponse> Stop(StopRequest request) => Task.FromResult(new StopResponse(++_stops > 1));

        public override Task<Response?> Exit(ExitRequest request)
        {
            Event.TrySetResult("exit");
            return base.Exit(request);
        }
    }

    private static ServiceReference Create(ActorSystem system)
    {
        Probe.Event = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor>
        {
            [Kind] = ServiceDescriptor.Resolve<Probe>()
        }, _ => Plan);
        return (ServiceReference)new ServiceFactory(system).New(new ServiceIdentity(Kind, "main"));
    }

    [Fact]
    public async Task 初始化被拒绝后只退出_不能再执行启动()
    {
        await using var system = new ActorSystem();
        var target = Create(system);
        try
        {
            Assert.False((await target.Request(new InitRequest { Args = [false] }, Timeout))?.Ok);
            Assert.Equal("exit", await Probe.Event.Task.WaitAsync(Timeout));
        }
        finally { await system.Root.StopAsync(target.Pid); }
    }

    [Fact]
    public async Task 停服被拒绝后服务仍能重试()
    {
        await using var system = new ActorSystem();
        var target = Create(system);
        try
        {
            Assert.True((await target.Request(new InitRequest(), Timeout))?.Ok);
            Assert.Equal("start", await Probe.Event.Task.WaitAsync(Timeout));
            Probe.Event = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.False((await target.Request(new StopRequest(), Timeout))?.Ok);
            Assert.True((await target.Request(new StopRequest(), Timeout))?.Ok);
            Assert.Equal("exit", await Probe.Event.Task.WaitAsync(Timeout));
        }
        finally { await system.Root.StopAsync(target.Pid); }
    }

    [Fact]
    public async Task 就绪后基线被同内容的新定义替换_提交失败且候选退役()
    {
        await using var system = new ActorSystem();
        var main = Create(system);
        var tx = new Transaction();
        try
        {
            var baseline = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(Kind));
            var change = main.Request(new ReloadRequest(baseline, baseline with { }, tx), Timeout);
            Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
            var candidate = Assert.Single(ContextRegistry.List(), c =>
                c.Owner == $"{Kind}:main" && c.State == ContextState.Candidate);

            ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor>
            {
                [Kind] = baseline.Descriptor
            }, _ => Plan);
            var replacement = ServiceRegistry.GetDefinition(Kind);
            Assert.Equal(baseline, replacement);
            Assert.NotSame(baseline, replacement);
            tx.Commit();
            var error = await Assert.ThrowsAsync<CallException>(() => change);
            Assert.Contains("definition changed", error.Message);
            Assert.Same(replacement, ServiceRegistry.GetDefinition(Kind));
            var active = Assert.Single(ContextRegistry.List(), c =>
                c.Owner == candidate.Owner && c.State == ContextState.Active);
            Assert.Equal(candidate.ReplacesId, active.Id);
            Assert.NotEqual(ContextState.Candidate, ContextRegistry.GetInfo(candidate.Id)?.State);
            Assert.True((await main.Request(new InitRequest(), Timeout))?.Ok);
        }
        finally
        {
            tx.Rollback();
            await system.Root.StopAsync(main.Pid);
        }
    }

    [Fact]
    public async Task 单例拒绝额外身份_不执行构造函数也不能绕过登记检查()
    {
        await using var system = new ActorSystem();
        var main = Create(system);
        var other = new ServiceIdentity(Kind, "other");
        var reference = new ServiceReference(system, other, main.Pid);
        var constructions = 0;
        Probe.Construct = () => constructions++;
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ServiceFactory(system).New(other));
            Assert.Equal(0, constructions);
            var definition = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(Kind));
            Assert.Throws<InvalidOperationException>(() => ServiceRegistry.Register(reference, definition));
            Assert.Null(ServiceRegistry.TryGetReference(other));
            Assert.Same(main, ServiceRegistry.Get(main.Identity));
        }
        finally
        {
            Probe.Construct = null;
            ServiceRegistry.Remove(reference);
            if (ServiceRegistry.TryGetReference(other) is { } extra) await system.Root.StopAsync(extra.Pid);
            await system.Root.StopAsync(main.Pid);
        }
    }

    [Fact]
    public async Task 创建期间定义被替换_未登记的旧实例不能在提交后出现()
    {
        await using var system = new ActorSystem();
        var factory = new ServiceFactory(system);
        var descriptor = ServiceDescriptor.Resolve<Probe>() with { Amount = 2 };
        void Publish() => ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor>
        {
            [Kind] = descriptor
        }, _ => Plan);
        Publish();
        var first = (ServiceReference)factory.New(new ServiceIdentity(Kind, "1"));
        var other = new ServiceIdentity(Kind, "2");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        Probe.Construct = () =>
        {
            entered.TrySetResult();
            if (!resume.Wait(Timeout)) throw new TimeoutException();
        };
        var create = Task.Run(() => factory.New(other));
        try
        {
            await entered.Task.WaitAsync(Timeout);
            Probe.Construct = null;
            Publish();
            resume.Set();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => create);
            Assert.Contains("definition changed", error.Message);
            Assert.Null(ServiceRegistry.TryGetReference(other));
            Assert.Same(factory.New(other), ServiceRegistry.Get(other));
        }
        finally
        {
            resume.Set();
            Probe.Construct = null;
            await Record.ExceptionAsync(() => create);
            if (ServiceRegistry.TryGetReference(other) is { } reference) await system.Root.StopAsync(reference.Pid);
            await system.Root.StopAsync(first.Pid);
        }
    }
}
