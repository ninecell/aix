namespace Aix.Core.Messaging;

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

public class AdminRequest : Request<AdminResponse>;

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

public sealed class InitResponse(bool ok) : Response(ok);

public sealed class StopResponse(bool ok) : Response(ok);

public sealed class ExitResponse(bool ok) : Response(ok);

// error 是给 admin HTTP 客户端的失败详情, 成功时为 null
public sealed class AdminResponse(bool ok, string? error = null) : Response(ok)
{
    public string? Error { get; init; } = error;
}

#endregion
