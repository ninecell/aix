namespace Aix.Core.Messaging;

public abstract class Request;

public abstract class Request<T> : Request where T : Response;

// 热更请求
public class ReloadRequest(List<string> files) : Request<ReloadResponse>
{
    // 要热更的程序集路径(相对或绝对)
    public List<string> Files = files;
}

public class InitRequest : Request<InitResponse>;

public class StartRequest : Request;

public class StopRequest : Request<StopResponse>;

public class ExitRequest : Request;
