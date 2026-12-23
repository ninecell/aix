using System.Collections.Concurrent;
using Aix.Core;
using Aix.Service;
using Aix.Service.Messaging;

namespace SampleBoot;

// 登记不等于起:它有 [ServiceDescriptor]、会被 Discover 扫进登记表,
// 但没人报它、没人依赖它,也不被依赖补全拉进,启动清单里就没有它
[ServiceDescriptor("sample.Hub")]
public sealed class Hub : Service
{
    public Hub()
    {
        BootOrder.Order.Add("sample.Hub");
    }
}

// 单独交给测试中的管理器启动，用进程内的队列观测不同装载环境的真实退出顺序。
[ServiceDescriptor("sample.Cleanup", Amount = 3)]
public sealed class Cleanup : Service
{
    private static ConcurrentQueue<string> Events =>
        (ConcurrentQueue<string>)AppContext.GetData("SampleBoot.CleanupEvents")!;

    public override Task<InitResponse> Init(InitRequest req)
    {
        Events.Enqueue($"init:{Identity.Uid}");
        return Task.FromResult(new InitResponse(Identity.Uid != "3"));
    }

    public override Task<StopResponse> Stop(StopRequest request)
    {
        Events.Enqueue($"stop:{Identity.Uid}");
        var reject = Identity.Uid == "2" && request.Reason == "startup failed" &&
                     AppContext.GetData("SampleBoot.RejectCleanup") is true;
        return Task.FromResult(new StopResponse(!reject));
    }

    public override async Task<Response?> Exit(ExitRequest request)
    {
        if (Identity.Uid == "3")
        {
            var release = (TaskCompletionSource)AppContext.GetData("SampleBoot.ReleaseExit")!;
            ((TaskCompletionSource)AppContext.GetData("SampleBoot.Exiting")!).SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Events.Enqueue($"exit:{Identity.Uid}");
        return null;
    }
}
