using Aix.Logging;
using Aix.Service.Messaging;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    // 等待服务实例退出并完成清理的最长时间。
    private static readonly TimeSpan RetirementTimeout = TimeSpan.FromMinutes(1);

    // 收到停止信号后请求服务管理器停止业务服务，并等待管理器退出。
    // 注意：请求失败时等下一次信号再试；确认停止后若清理失败，则直接报告错误。
    private async Task StopSignal(StopGate gate, ServiceReference manager)
    {
        while (true)
        {
            await gate.Stopped;
            Logger.Info("preparing to stop server, reason:{reason}", gate.Reason);
            try
            {
                await RequestStop(manager, gate.Reason, TimeSpan.FromMinutes(60));
                break;
            }
            catch (Exception e)
            {
                Logger.Error(e, "server stop failed");
                gate.Rearm();
            }
        }

        // 停止确认只表明管理器同意退出，不能代替清理完成的通知。
        await WaitForRetirement(manager);
    }

    // 请求停止指定服务，并等待该实例退出。
    // 说明：timeout 只限制等待停止响应的时间，退出清理另有时限。
    internal static async Task StopAndRetire(ServiceReference service, string? reason, TimeSpan? timeout)
    {
        await RequestStop(service, reason, timeout);
        await WaitForRetirement(service);
    }

    // 向仍在运行的原实例发送停止请求，未获确认时抛出异常。
    private static async Task RequestStop(ServiceReference service, string? reason, TimeSpan? timeout)
    {
        // 重试时同名服务可能已重启，不能误停新实例。
        if (!ReferenceEquals(ServiceRegistry.TryGetReference(service.Identity), service)) return;
        if (await service.Request(new StopRequest { Reason = reason }, timeout) is not { Ok: true })
            throw new InvalidOperationException($"Service stop failed: {service.Identity}");
    }

    // 等待指定实例退出，超时时报告服务标识。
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
