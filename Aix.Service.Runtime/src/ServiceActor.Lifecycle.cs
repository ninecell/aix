using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceActor
{
    // 表示本实例是否已成功初始化，用于避免重复初始化。
    private bool _inited;

    // 表示服务已同意停止，正在等待退出。
    private bool _stopping;

    #region service lifecycle methods

    // 初始化服务，成功后安排启动，拒绝或抛出异常时安排退出。
    // 说明：重复请求已初始化的实例会直接返回成功，不会再次安排启动。
    private async Task<InitResponse> Init(InitRequest request)
    {
        if (_inited) return new InitResponse(true);
        try
        {
            var resp = await _runtime.Service.Init(request);
            if (!resp.Ok)
            {
                _serviceContext.Self.Send(new ExitRequest());
                return resp;
            }
            _inited = true;
            _serviceContext.Self.Send(new StartRequest());
            return resp;
        }
        catch (Exception e)
        {
            _serviceContext.Self.Send(new ExitRequest());
            throw new Exception($"Failed to init service {Identity}", e);
        }
    }

    // 调用当前服务对象的启动方法。
    private Task<Response?> Start(StartRequest request)
    {
        return _runtime.Service.Start(request);
    }

    // 请求服务做好停止准备，成功后安排退出。
    // 说明：失败时服务仍可处理请求，再次请求停止会重新执行准备工作。
    private async Task<StopResponse> Stop(StopRequest request)
    {
        // 退出请求仍在排队时，重复的停止请求不能再次执行清理。
        if (_stopping) return new StopResponse(true);

        try
        {
            var resp = await _runtime.Service.Stop(request);
            if (!resp.Ok) return resp;
            _stopping = true;
            _serviceContext.Self.Send(new ExitRequest());
            return resp;
        }
        catch (Exception e)
        {
            throw new Exception($"Failed to stop service {Identity}", e);
        }
    }

    // 调用服务的退出方法，并在清理结束后请求停止当前 Actor。
    // 注意：即使清理失败也会请求停止，此方法不返回业务响应。
    private async Task<Response?> Exit(ExitRequest request)
    {
        try
        {
            await _runtime.Service.Exit(request);
        }
        catch (Exception e)
        {
            _serviceContext.Warn(e, "exit service failed");
        }
        finally
        {
            var actor = _serviceContext.ActorContext;
            // Actor 只能在当前消息处理完后停止，在这里等待 StopAsync 完成会造成死锁。
            // ReSharper disable once MethodHasAsyncOverload
            actor.Stop(actor.Self);
            // 正常停止时需等到 Stopped 通知后再移除登记并释放运行环境。
        }

        return null;
    }

    #endregion
}
