using Aix.Core.Messaging;
using Proto;
using Xunit;

namespace Aix.Core.Tests.Messaging;

internal sealed class PingRequest : Request<PingResponse>;

internal sealed class PingResponse() : Response(true);

// 超时参数怎么交给 proto: 不限时要真的不挂计时器, 有限值到点超时, 越界的值进 proto 之前就拦下
public sealed class RequestTimeoutTests
{
    [Fact]
    public async Task 不限时_不挂计时器_回信不来就一直等()
    {
        // 这个系统的默认请求超时调成 200 毫秒: 要是"不限时"误走了用默认超时的重载, 200 毫秒就会超时
        var system = new ActorSystem(ActorSystemConfig.Setup().WithActorRequestTimeout(TimeSpan.FromMilliseconds(200)));
        try
        {
            var silent = system.Root.Spawn(Props.FromFunc(_ => Task.CompletedTask)); // 收到什么都不回
            var pending = Message.RequestRaw(system.Root, silent, new PingRequest(), Timeout.InfiniteTimeSpan);

            await Task.Delay(1000);
            Assert.False(pending.IsCompleted);
        }
        finally
        {
            await system.ShutdownAsync();
        }
    }

    [Fact]
    public async Task 有限值_到点抛超时()
    {
        var system = new ActorSystem();
        try
        {
            var silent = system.Root.Spawn(Props.FromFunc(_ => Task.CompletedTask));
            await Assert.ThrowsAsync<TimeoutException>(() =>
                Message.RequestRaw(system.Root, silent, new PingRequest(), TimeSpan.FromMilliseconds(50)));
        }
        finally
        {
            await system.ShutdownAsync();
        }
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(0.5d)]
    [InlineData(-2d)]
    [InlineData(4294967295d)] // 比计时器上限多 1 毫秒
    public async Task 越界的值_进proto之前就拦下(double milliseconds)
    {
        var system = new ActorSystem();
        try
        {
            var silent = system.Root.Spawn(Props.FromFunc(_ => Task.CompletedTask));
            // 当场同步抛出, 不是装在返回的 Task 里: 证明还没进 proto 就拦下了
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = Message.RequestRaw(system.Root, silent, new PingRequest(), TimeSpan.FromMilliseconds(milliseconds));
            });
        }
        finally
        {
            await system.ShutdownAsync();
        }
    }
}
