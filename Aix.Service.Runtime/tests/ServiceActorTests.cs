using Aix.Alc;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using Xunit;

namespace Aix.Service.Runtime.Tests;

// 检查服务拒绝生命周期请求或定义在处理中发生变化时，Actor 和登记表是否仍然一致。
[Collection("Service system")]
public sealed class ServiceActorTests
{
    private const string Kind = "test.lifecycle";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    // 让测试和服务共用 Probe 类型，以便直接观察构造和生命周期事件。
    private static readonly AssemblyPlan Plan = AssemblyPlan.FromFiles([], AssemblySource.FromDefault(typeof(Probe).Assembly));

    // 提供可控制的构造过程和生命周期结果，用于观察 Actor 后续执行的操作。
    [ServiceDescriptorAttribute(Kind)]
    public sealed class Probe : Service
    {
        // 在构造期间通知测试，必要时暂停创建。
        internal static Action? Construct;
        // 记录第一个启动或退出事件，便于检查处理顺序。
        internal static TaskCompletionSource<string> Event = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // 记录停止尝试次数，让服务只拒绝第一次停止。
        private int _stops;

        public Probe() => Construct?.Invoke();

        // 用是否传入参数控制初始化结果。
        public override Task<InitResponse> Init(InitRequest req) => Task.FromResult(new InitResponse(req.Args.Length == 0));

        public override Task<Response?> Start(StartRequest request)
        {
            Event.TrySetResult("start");
            return base.Start(request);
        }

        // 第一次拒绝停止，之后同意退出。
        public override Task<StopResponse> Stop(StopRequest request) => Task.FromResult(new StopResponse(++_stops > 1));

        public override Task<Response?> Exit(ExitRequest request)
        {
            Event.TrySetResult("exit");
            return base.Exit(request);
        }
    }

    // 登记并创建一个尚未初始化的样例实例，清除上一轮事件。
    private static ServiceReference Create(ActorSystem system)
    {
        Probe.Event = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ServiceRegistry.RegisterDescriptors(new Dictionary<string, ServiceDescriptor>
        {
            [Kind] = ServiceDescriptor.Resolve<Probe>()
        }, _ => Plan);
        return (ServiceReference)new ServiceFactory(system).New(new ServiceIdentity(Kind, "main"));
    }

    // 启动和退出共用一个信号。若错误地先执行了启动，首次事件就不可能是退出。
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

    // 同一对象第二次才会同意停止，可据此判断首次拒绝后是否仍由原对象处理请求。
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

    // 准备完成后重新发布相同内容，排除按值比较误把过期更新当作有效更新的情况。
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
                c.Name == $"{Kind}:main" && c.State == ContextState.Active &&
                ServiceRegistry.VersionOf(c) is { IsCandidate: true });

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
                c.Name == candidate.Name && c.State == ContextState.Active);
            Assert.Equal(ServiceRegistry.VersionOf(candidate)?.ReplacesId, active.Id);
            Assert.NotEqual(ContextState.Active, ContextRegistry.GetInfo(candidate.Id)?.State);
            Assert.True((await main.Request(new InitRequest(), Timeout))?.Ok);
        }
        finally
        {
            tx.Rollback();
            await system.Root.StopAsync(main.Pid);
        }
    }

    // 用构造次数检查拒绝是否足够早，再直接尝试登记，确认两处检查都保留原单例。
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

    // 将第二个实例暂停在构造期间，使定义恰好在创建与登记之间变化。失败后应能立即用同一身份重建。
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
