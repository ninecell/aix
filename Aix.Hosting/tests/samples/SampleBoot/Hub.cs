using System.Collections.Concurrent;
using Aix.Core;
using Aix.Service;
using Aix.Service.Messaging;

namespace SampleBoot;

// 提供一个已登记但未列入启动清单、也不被其他服务依赖的服务，节点不应启动它。
[ServiceDescriptor("sample.Hub")]
public sealed class Hub : Service
{
    public Hub()
    {
        BootOrder.Order.Add("sample.Hub");
    }
}

// 模拟第三个实例初始化失败，检查管理器如何清理前两个实例。
[ServiceDescriptor("sample.Cleanup", Amount = 3)]
public sealed class Cleanup : Service
{
    // 记录所有实例的初始化、停止和退出顺序。
    // 说明：测试在启动前设置进程共享的队列，避免不同加载上下文各自记录。
    private static ConcurrentQueue<string> Events =>
        (ConcurrentQueue<string>)AppContext.GetData("SampleBoot.CleanupEvents")!;

    // 让前两个实例初始化成功，第三个实例拒绝初始化。
    public override Task<InitResponse> Init(InitRequest req)
    {
        Events.Enqueue($"init:{Identity.Uid}");
        return Task.FromResult(new InitResponse(Identity.Uid != "3"));
    }

    // 按测试设置决定第二个实例是否拒绝启动失败后的清理请求。
    public override Task<StopResponse> Stop(StopRequest request)
    {
        Events.Enqueue($"stop:{Identity.Uid}");
        var reject = Identity.Uid == "2" && request.Reason == "startup failed" &&
                     AppContext.GetData("SampleBoot.RejectCleanup") is true;
        return Task.FromResult(new StopResponse(!reject));
    }

    // 让第三个实例推迟退出，以检查管理器是否等它退出后才开始清理。
    public override async Task<Response?> Exit(ExitRequest request)
    {
        if (Identity.Uid == "3")
        {
            // 测试启动服务前已设置两个同步信号，以便观察并控制第三个实例的退出时机。
            var release = (TaskCompletionSource)AppContext.GetData("SampleBoot.ReleaseExit")!;
            ((TaskCompletionSource)AppContext.GetData("SampleBoot.Exiting")!).SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Events.Enqueue($"exit:{Identity.Uid}");
        return null;
    }
}
