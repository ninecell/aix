using Aix.Core;

namespace Aix.Service.Messaging;

// 标记应当优先处理的请求。
// 说明：同一队列内按入队顺序处理，优先请求不会打断正在处理的消息。
// 说明：连续取出 32 条优先消息后，若有普通消息等待，先取一条普通消息。两队列都空时重新计数。
// 注意：有先后依赖的请求应使用相同的优先级，否则后发的请求可能先被处理。
public interface IPriorityRequest;

// 标记由运行时优先处理的服务生命周期请求。
internal interface ILifecycleRequest : IPriorityRequest;

// 定义发给服务的请求，无需响应时可直接继承此类。
public abstract class Request : IRequest
{
    // 判断请求是否属于服务生命周期操作。
    internal bool IsLifecycleRequest()
    {
        return this is ILifecycleRequest;
    }
}

// 声明期望收到 T 类型响应的服务请求。
public abstract class Request<T> : Request, IRequest<T> where T : Response;
