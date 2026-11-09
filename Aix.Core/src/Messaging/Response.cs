namespace Aix.Core.Messaging;

public abstract class Response;

// 手动回信/故意不回的标记：Dispatch 见到它不再自动 Respond
public sealed class NoRet : Response
{
    public static readonly NoRet Value = new();

    private NoRet()
    {
    }
}

public sealed class Error : Response
{
    public required string Code { get; init; }
    public required string Message { get; init; }
}

// 热更响应
public sealed class ReloadResponse : Response;

public sealed class InitResponse : Response;

public sealed class StopResponse : Response;
