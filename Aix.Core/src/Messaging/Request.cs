namespace Aix.Core.Messaging;

// 声明周期函数的标记，没有其他用途
internal interface ILifecycleRequest;

public abstract class Request
{
    // 这条消息是不是框架自己的生命周期命令
    internal bool IsLifecycleRequest()
    {
        return this is ILifecycleRequest;
    }
}

public abstract class Request<T> : Request where T : Response;

