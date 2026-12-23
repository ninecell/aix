using Aix.Core;
using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceActor
{
    // 找到这条消息的处理方法, 调用它; 有人在等回信, 就把返回值回给它。
    // 这里不接异常: 出错交给 ReceiveAsync 统一处理
    private async Task Dispatch(IContext actorContext)
    {
        if (actorContext.Message is not IRequest request) return;
        _serviceContext.BeginRequest();

        // 业务 stop 已成功、退出已在走: 业务消息不再处理,立刻回"正在退出"
        // 框架自己的命令照常放行(重复的 stop 指令必须能进来)
        if (_stopping && request is not ILifecycleRequest)
        {
            if (request is ReloadRequest reload) reload.Transaction.Failed();
            _serviceContext.Warn("service is stopping, rejecting request {request}", request.GetType().Name);
            if (actorContext.Sender is not null)
                _serviceContext.Respond(
                    new Error(CallException.Unavailable, $"{Identity} is stopping")
                );
            return;
        }

        if (request is EncodedRequest encoded)
        {
            var message = Codec?.Decode(encoded.Id, encoded.Bytes);
            request = message is IRequest decoded and not ILifecycleRequest
                ? decoded : throw new InvalidOperationException($"Invalid request: {encoded.Id}");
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

    // 生命周期和换代由邮箱串行调度，业务处理表只属于当代。
    private async Task<IResponse?> Handle(IContext actorContext, IRequest request)
    {
        return request switch
        {
            InitRequest r => await Init(r),
            StartRequest r => await Start(r),
            StopRequest r => await Stop(r),
            ExitRequest r => await Exit(r),
            ReloadRequest r => await Reload(r),
            _ => await _runtime.Invoke(request, actorContext.Sender is not null)
        };
    }
}
