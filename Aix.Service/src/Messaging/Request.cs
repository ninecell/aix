using Aix.Core;

namespace Aix.Service.Messaging;

// 优先消息的标记，没有其他用途。
// 消息类实现了它，这条消息就进目标服务的优先队列：服务取下一条消息时先看优先队列，
// 排在它前面、还在普通队列里等的消息要往后让。
// 所以有先后依赖的两条消息，要么都标成优先，要么都不标(只标其中一条，两条的先后就不保证了)。
// 同一条队列内部还是先来先处理；服务正在处理的那条消息不会被它打断。
// "优先的先处理"只有一个例外: 服务连续处理了 32 条优先消息之后，普通队列里还有消息在等的话，下一条先处理普通的(两条队列都空过一次，这个数就从头数)。
// 用来放"越晚处理代价越大"的少量消息。写法例如: class RescueRequest : Request, IPriorityRequest;
public interface IPriorityRequest;

// 生命周期请求的标记，没有其他用途。
// 生命周期请求也是优先消息，所以继承上面的标记
internal interface ILifecycleRequest : IPriorityRequest;

public abstract class Request : IRequest
{
    // 这条消息是不是框架自己的生命周期命令
    internal bool IsLifecycleRequest()
    {
        return this is ILifecycleRequest;
    }
}

public abstract class Request<T> : Request, IRequest<T> where T : Response;
