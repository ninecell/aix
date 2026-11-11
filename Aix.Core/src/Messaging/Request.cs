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

// 热更请求
public class ReloadRequest(List<string> files) : Request<ReloadResponse>
{
    // 要热更的程序集路径(相对或绝对)
    public List<string> Files = files;
}

public class InitRequest : Request<InitResponse>, ILifecycleRequest
{
    public object?[] Args = [];
}

public class StartRequest : Request, ILifecycleRequest;

public class StopRequest : Request<StopResponse>, ILifecycleRequest
{
    public string? Reason;
}

public class ExitRequest : Request, ILifecycleRequest;
