using Aix.Core;
using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceActor
{
    // 处理当前请求，在需要回复时将处理结果发给请求方。
    // 说明：返回 NoRet 表示不自动回复，处理异常由 ReceiveAsync 统一报告。
    private async Task Dispatch(IContext actorContext)
    {
        if (actorContext.Message is not IRequest request) return;
        _serviceContext.BeginRequest();

        // 停止已获同意，仍须允许退出请求和重复的停止请求进入。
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
            // 编码后的业务请求不能冒充由框架直接发送的生命周期请求。
            var message = Codec?.Decode(encoded.Id, encoded.Bytes);
            request = message is IRequest decoded and not ILifecycleRequest
                ? decoded : throw new InvalidOperationException($"Invalid request: {encoded.Id}");
        }

        var reply = await Handle(actorContext, request);
        if (reply is NoRet) return;

        var sender = actorContext.Sender;
        // Send 不等待响应，即使处理方法返回了结果也不发送。
        if (sender is null) return;

        if (reply is null)
        {
            if (!_serviceContext.Replied)
                _serviceContext.Error($"request not been respond, {request.GetType().Name}");
            return;
        }

        _serviceContext.Respond(reply);
    }

    // 将生命周期和热更新请求交给 Actor 处理，其余请求交给当前版本的服务对象。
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
