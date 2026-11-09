using Aix.Core.Messaging;
using ActorContext = Proto.IContext;

namespace Aix.Core.Runtime;

// service message dispatcher

public partial class Runtime
{
    // 找到这条消息的处理方法, 调用它; 有人在等回信, 就把返回值回给它。
    // 这里不接异常: 出错交给 ReceiveAsync 统一处理
    private async Task Dispatch(ActorContext context)
    {
        // 生命周期消息(Started、Stopping 等)的处理还没做, 先跳过
        if (context.Message is not Request request) return;
        _context.BeginRequest();

        var reply = await Handle(request);
        if (reply is NoRet) return;

        var sender = context.Sender;
        if (reply is null)
        {
            if (sender is not null && !_context.Replied)
                _context.Error($"request not been respond, {request.GetType().Name}");
            return;
        }

        context.Respond(reply);
    }

    // 调用业务处理方法(handler 表还没做)
    private Task<Response?> Handle(Request request)
    {
        if (request is ReloadRequest reloadRequest) return Reload(reloadRequest);
        throw new NotImplementedException();
    }
}
