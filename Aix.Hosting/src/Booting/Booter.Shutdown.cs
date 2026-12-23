using Aix.Logging;
using Aix.Service.Messaging;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    private static readonly TimeSpan RetirementTimeout = TimeSpan.FromMinutes(1);

    private async Task StopSignal(StopGate gate, ServiceReference manager)
    {
        while (true)
        {
            await gate.Stopped;
            Log.Info("preparing to stop server, reason:{reason}", gate.Reason);
            try
            {
                await RequestStop(manager, gate.Reason, TimeSpan.FromMinutes(60));
                break;
            }
            catch (Exception e)
            {
                // 业务停服失败保活，等下一次人工信号重试。只向原管理器发送请求。
                Log.Error(e, "server stop failed");
                gate.Rearm();
            }
        }

        // 已接受 Stop 的管理器不会再处理业务请求。退役失败要报告，而不是重新等人工喊停。
        await WaitForRetirement(manager);
    }

    internal static async Task StopAndRetire(ServiceReference service, string? reason, TimeSpan? timeout)
    {
        await RequestStop(service, reason, timeout);
        await WaitForRetirement(service);
    }

    private static async Task RequestStop(ServiceReference service, string? reason, TimeSpan? timeout)
    {
        // 重试时已退出的实例不重发，也不能误停同名的新实例。仍要检查原引用的退役结果。
        if (!ReferenceEquals(ServiceRegistry.TryGetReference(service.Identity), service)) return;
        if (await service.Request(new StopRequest { Reason = reason }, timeout) is not { Ok: true })
            throw new InvalidOperationException($"Service stop failed: {service.Identity}");
    }

    private static async Task WaitForRetirement(ServiceReference service)
    {
        try
        {
            await service.Retired.WaitAsync(RetirementTimeout);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"Service retirement timed out: {service.Identity}", e);
        }
    }
}
