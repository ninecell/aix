using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

internal sealed class ReloadResponse(bool ok) : Response(ok);

internal sealed class ReloadRequest(ServiceDefinition definition, Transaction transaction) : Request<ReloadResponse>, IPriorityRequest
{
    internal ServiceDefinition Definition { get; } = definition;
    internal Transaction Transaction { get; } = transaction;
}
