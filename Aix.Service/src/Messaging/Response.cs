using Aix.Core;

namespace Aix.Service.Messaging;

public abstract class Response(bool ok) : IResponse
{
    public bool Ok { get; } = ok;
}
