namespace Aix.Core.Messaging;

public abstract class Response(bool ok)
{
    protected bool Ok { get; } = ok;
}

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

public sealed class ReloadResponse(bool ok) : Response(ok);

public sealed class InitResponse(bool ok) : Response(ok);

public sealed class StopResponse(bool ok) : Response(ok);
