namespace Aix.Service.Messaging;

// 框架内置请求

#region requests

public class InitRequest : Request<InitResponse>, ILifecycleRequest
{
    public object?[] Args = [];
}

public class StartRequest : Request, ILifecycleRequest;

public class StopRequest : Request<StopResponse>, ILifecycleRequest
{
    public string? Reason;
}

public class ExitRequest : Request<ExitResponse>, ILifecycleRequest;

// TODO: 使用优先消息
public class AdminRequest : Request<AdminResponse>
{
    // 每个词单独传递，保留空格、空字符串和重复选项。
    public string[] Args { get; init; } = [];
}

#endregion

#region responses

// 手动回信/故意不回的标记：Dispatch 见到它不再自动 Respond
public sealed class NoRet : Response
{
    public static readonly NoRet Value = new();

    private NoRet() : base(true)
    {
    }
}

public sealed class Error(string code, string message) : Response(false)
{
    public string Code { get; init; } = code;
    public string Message { get; init; } = message;
}

public sealed class InitResponse(bool ok) : Response(ok)
{
    // 服务拒绝初始化时，可提供一条适合直接展示给调用者的原因。
    public string? Error { get; init; }
}

public sealed class StopResponse(bool ok) : Response(ok);

public sealed class ExitResponse(bool ok) : Response(ok);

// 命令退出码和两路输出原样交回命令行，HTTP 错误也可以只返回错误说明。
public sealed class AdminResponse(bool ok, string? error = null) : Response(ok)
{
    public int ExitCode { get; init; } = ok ? 0 : 1;
    public string Output { get; init; } = "";
    public string? Error { get; init; } = error;
}

#endregion
