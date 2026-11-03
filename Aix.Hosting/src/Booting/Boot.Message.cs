using Aix.Core.Messaging;
using Aix.Core.Service;

namespace Aix.Hosting.Booting;

// boot request
internal sealed class BootRequest : Request<BootResponse>
{
}

internal sealed class BootResponse : Response
{
    public required IReadOnlyList<Reference> Started { get; init; }
}
