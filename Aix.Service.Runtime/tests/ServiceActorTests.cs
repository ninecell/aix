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
    public async Task 创建期间已换代_未登记的旧实例不能在提交后出现()
    {
        await using var system = new ActorSystem();
        var main = Create(system);
        var other = new ServiceIdentity(Kind, "other");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var tx = new Transaction();
        Probe.Construct = () =>
        {
            entered.TrySetResult();
            if (!resume.Wait(Timeout)) throw new TimeoutException();
        };
        var create = Task.Run(() => new ServiceFactory(system).New(other));
        try
        {
            await entered.Task.WaitAsync(Timeout);
            Probe.Construct = null;
            var next = new ServiceDefinition(ServiceDescriptor.Resolve<Probe>(), Plan);
            var reload = main.Request(new ReloadRequest(next, tx), Timeout);
            Assert.True(await tx.ReadyTask.WaitAsync(Timeout));
            tx.Commit();
            Assert.True((await reload)?.Ok);
            resume.Set();
            await Assert.ThrowsAsync<InvalidOperationException>(() => create);
            Assert.Null(ServiceRegistry.TryGetReference(other));
        }
        finally
        {
            tx.Rollback();
            resume.Set();
            Probe.Construct = null;
            await Record.ExceptionAsync(() => create);
            if (ServiceRegistry.TryGetReference(other) is { } reference) await system.Root.StopAsync(reference.Pid);
            await system.Root.StopAsync(main.Pid);
        }
    }
}
