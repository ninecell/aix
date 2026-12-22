using Aix.Core;
using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

public partial class ServiceActor
{
    // 找到这条消息的处理方法, 调用它; 有人在等回信, 就把返回值回给它。
    // 这里不接异常: 出错交给 ReceiveAsync 统一处理
    private async Task Dispatch(IContext actorContext)
    {
        // 生命周期消息(Started、Stopping 等)的处理还没做, 先跳过
        if (actorContext.Message is not Request request) return;
        _serviceContext.BeginRequest();

        // 业务 stop 已成功、退出已在走: 业务消息不再处理,立刻回"正在退出"
        // 框架自己的命令照常放行(重复的 stop 指令必须能进来)
        if (_stopping && !request.IsLifecycleRequest())
        {
            _serviceContext.Warn("service is stopping, rejecting request {request}", request);
            if (actorContext.Sender is not null)
                _serviceContext.Respond(
                    new Error(CallException.Unavailable, $"{Kind}.{Identity} is stopping")
                );
            return;
        }

        var reply = await Handle(actorContext, request);
        if (reply is NoRet) return;

        var sender = actorContext.Sender;
        // Send 发来的: 没人等回信, 返回值直接丢掉
        if (sender is null) return;

        if (reply is null)
        {
            if (!_serviceContext.Replied)
                _serviceContext.Error($"request not been respond, {request.GetType().Name}");
            return;
        }

        _serviceContext.Respond(reply);
    }

    // 调用业务处理方法(handler 表还没做)
    private async Task<IResponse?> Handle(IContext actorContext, IRequest request)
    {
        return request switch
        {
            InitRequest r => await Init(r),
            StartRequest r => await Start(r),
            StopRequest r => await Stop(r),
            ExitRequest r => await Exit(r),
            _ => await Invoke(actorContext, request)
        };
    }
}
