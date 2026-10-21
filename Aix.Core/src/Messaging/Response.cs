namespace Aix.Core.Messaging;

public abstract class Response
{
}

public sealed class Error : Response
{
    public required string Code { get; init; }
    public required string Message { get; init; }
}
