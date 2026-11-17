namespace Aix.Core.Messaging;

public abstract class Response(bool ok)
{
    public bool Ok { get; } = ok;
}
