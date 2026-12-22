using Aix.Core;
using Proto;

namespace Aix.Service.Runtime;

internal sealed class ServiceFactory : IServiceFactory
{
    private readonly ActorSystem _actorSystem = new();

    public IServiceReference New(IServiceIdentity identity)
    {
        return ServiceRegistry.GetDescriptor(identity.Kind) == null
            ? throw new Exception($"Service not registered: {identity}")
            : Spawn(identity);
    }

    public IServiceReference? GetReference(IServiceIdentity identity)
    {
        return ServiceRegistry.TryGetReference(identity);
    }

    private IServiceReference Spawn(IServiceIdentity identity)
    {
        if (ServiceRegistry.Exists(identity))
            throw new Exception($"Service already exists: {identity}");

        var props = Props.Empty
            .WithProducer((_, ctx) => new ServiceActor(identity, ctx))
            .WithMailbox(MailboxProducer.Create);

        var pid = _actorSystem.Root.Spawn(props);
        var reference = ServiceRegistry.Get(identity);
        if (reference is null || !pid.Equals(reference.Pid))
            throw new Exception($"Failed to spawn service: {identity}");
        return reference;
    }
}
