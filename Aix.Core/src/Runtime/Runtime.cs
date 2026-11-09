using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Logging;
using Proto;
using ActorContext = Proto.IContext;

// aix 框架与 proto.actor 的连接层。
// 每个 `aix service` 在运行层面来看,都是由 `runtime` 来负责消息调度的

namespace Aix.Core.Runtime;

// 注: 不能使用泛型类型 Runtime<T>
// 否则框架层在创建具体 service 的 Runtime 实例时
// 会将业务层的 service class 绑死在框架层的 runtime 实例
// 从而导致 T 被框架层的 ALC 持有, 导致热更后无法释放 T
public sealed partial class Runtime : IActor
{
    // 具体服务的实例对象
    // 在热更时,该对象会使用新的程序包中的类的实例, 替换 actor 中旧的实例
    // 因此 service 实例中的状态数据需要用专门的流程进行处理
    // 参见 ServiceBase 中的具体逻辑
    [Reloadaware(Tips = "热更时要用新实例替换老实例")] private readonly ServiceBase _service;
    private readonly Context _context;


    internal Runtime(string kind, Identity identity, ActorContext ctx)
    {
        if (!Meta.Get(kind, out var meta)) throw new Exception($"Service meta not found for {kind}");
        _service = (ServiceBase)Activator.CreateInstance(meta.Class)!;
        _context = new Context(kind, identity, ctx);
        _service.Setup(_context);
    }

    // context: actor context, 每个 actor 只有一个
    // 处理一条消息时出错: 这条消息到此为止, 服务保留状态、接着处理下一条。
    // 异常不往外抛, 抛出去就交给 proto 的监督策略了
    public async Task ReceiveAsync(ActorContext context)
    {
        // Context.Current 的设置见 Message.Call 里的说明
        Context.Set(_context);
        _service.Log.Debug("message received");
        try
        {
            // 必须在 try 里 await:
            // Dispatch 是 async 方法, 它抛的异常都装在返回的 Task 里
            // 直接 return 的话所有的异常，这里一个都接不住
            await Dispatch(context);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // OutOfMemoryException 不接: 交给 proto, 它会直接结束进程
            Fail(context, e);
        }
        finally
        {
            Context.Set(null);
        }
    }

    // 处理消息出错时统一走这里, Message.Call 的回调出错也走这里:
    // 记日志; 有人在等回信, 就给它回 Error, 让对方马上在调用处抛 CallException, 不用干等到超时
    internal void Fail(ActorContext context, Exception e)
    {
        Error error;
        if (e is CallException call)
        {
            // 调别的服务失败: 错误码和原因原样往上传。
            // 带上异常记 Warn, 堆栈里能看到是哪一行发起的调用; 对方处理时出错的完整堆栈, 对方自己已经记过
            _service.Log.Error(call, "call failed while handling {MessageType}: [{Code}] {Reason}",
                context.Message?.GetType().Name, call.Code, call.Message);
            error = new Error { Code = call.Code, Message = call.Message };
        }
        else
        {
            _service.Log.Error(e, "error while handling {MessageType}", context.Message?.GetType().Name);
            error = new Error
            {
                Code = CallException.Internal,
                Message = $"{_context.Kind}:{_context.Identity}: {e.Message}"
            };
        }

        // 有人在等回信才回。Message.Call 的回调出错时, 那条消息可能早就回过了, 这里会再回一次:
        // 多出来的那次会被 proto 丢掉, 不会送到别的请求方
        if (context.Sender is not null) context.Respond(error);
    }
}
