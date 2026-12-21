namespace Aix.Service.Messaging;

public abstract class Response(bool ok) : IMessage
{
    public bool Ok { get; } = ok;
}
