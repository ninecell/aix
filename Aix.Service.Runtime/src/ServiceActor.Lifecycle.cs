using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

public partial class ServiceActor
{
    private bool _inited;

    // 业务 stop 已成功、退出已在排队
    private bool _stopping;

    #region service lifecycle methods

    private async Task<InitResponse> Init(InitRequest request)
    {
        if (_inited) return new InitResponse(true);
        try
        {
            var resp = await _service.Init(request);
            _inited = true;
            _serviceContext.Self.Send(new StartRequest());
            return resp;
        }
        catch (Exception e)
        {
            _serviceContext.Self.Send(new ExitRequest());
            throw new Exception($"Failed to init service {Kind}.{Identity}", e);
        }
    }

    private Task<Response?> Start(StartRequest request)
    {
        return _service.Start(request);
    }

    private async Task<StopResponse> Stop(StopRequest request)
    {
        // 已经停过(成功)的:直接回成功,不再重跑业务 stop
        // 重复的 stop 指令,发几次效果跟发一次一样
        if (_stopping) return new StopResponse(true);

        // stop 是留给业务系统在停服前做准备工作的接口
        // 因此有可能会在 stop 过程中出错
        // 如果出错，框架这边不能强行让他 exit 掉
        // 而是应该让业务侧自行决定如何继续
        try
        {
            var resp = await _service.Stop(request);
            _stopping = true;
            _serviceContext.Self.Send(new ExitRequest());
            return resp;
        }
        catch (Exception e)
        {
            // 失败:不强行退,服务留着,由业务侧决定怎么继续
            // 想重试就再发一次 StopRequest(业务 stop 会重跑)
            throw new Exception($"Failed to stop service {Kind}.{Identity}", e);
        }
    }

    private async Task<Response?> Exit(ExitRequest request)
    {
        try
        {
            await _service.Exit(request);
        }
        catch (Exception e)
        {
            _serviceContext.Warn(e, "exit service failed");
        }
        finally
        {
            var actor = _serviceContext.ActorContext;
            // 不能换 StopAsync: 它等"真的死掉", 而真死要等本条消息(ExitRequest)处理完才轮到,
            // 本条正在这里等 = 永远等不完(死锁)。在 actor 外面停别人的时候才用 StopAsync
            // ReSharper disable once MethodHasAsyncOverload
            actor.Stop(actor.Self);
            Reference.Remove(_serviceContext.Kind, _serviceContext.Identity, actor.Self);
        }

        return null;
    }

    #endregion
}
