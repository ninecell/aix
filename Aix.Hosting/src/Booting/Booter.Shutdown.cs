using Aix.Core.Service;
using Aix.Hosting.Builtin;
using Aix.Logging;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    private readonly TimeSpan _waitTime = TimeSpan.FromMinutes(60);

    private async Task StopSignal(StopGate gate)
    {
        while (true)
        {
            await gate.Stopped;
            Log.Info("preparing to stop server, reason:{reason}", gate.Reason);
            try
            {
                var manager = Reference.Get<ServiceManager>()
                              ?? throw new Exception("service manager not found");
                // 外层不限时:时长预算压在 manager 的 per-child 超时里,循环必然有限
                // 停止过程中报的错，在 ServiceManager 那边会打印，这里不再重复打印
                var resp = await manager.Stop(gate.Reason, _waitTime);
                if (!resp.Ok) throw new Exception("service manager responded with error");
                break;
            }
            catch (Exception e)
            {
                // 停服失败:节点保活,等人工干预
                // 人工再给一次停止信号(Ctrl+C / admin) = 重试整轮
                Log.Error(e, "server stop failed");
                gate.Rearm();
            }
        }

        // 最后停 admin console(失败也没关系)
        await StopAdminConsole(gate);
    }

    private async Task StopAdminConsole(StopGate gate)
    {
        var admin = Reference.Get<AdminConsole>();
        if (admin == null) return;

        try
        {
            await admin.Stop(gate.Reason);
            Log.Info("server stop finished");
        }
        catch (Exception e)
        {
            Log.Warn(e, "admin console stop failed");
        }
    }
}
