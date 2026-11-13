namespace Aix.Core.Messaging;

public abstract class Response(bool ok)
{
    protected bool Ok { get; } = ok;
}
