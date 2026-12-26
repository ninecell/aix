using Aix.Core;
using Proto;
using MailboxProducer = Aix.Core.Mailbox.MailboxProducer;

namespace Aix.Service.Runtime;

internal sealed class ServiceFactory(ActorSystem actorSystem) : IServiceFactory
{
    internal ServiceFactory() : this(new ActorSystem()) { }

    public IServiceReference New(IServiceIdentity identity)
    {
        var descriptor = ServiceRegistry.GetDescriptor(identity.Kind)
                         ?? throw new Exception($"Service not registered: {identity}");
        ServiceRegistry.CheckIdentity(identity, descriptor);
        return Spawn(identity);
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

        var pid = actorSystem.Root.Spawn(props);
        var reference = ServiceRegistry.Get(identity);
        if (reference is null || !pid.Equals(reference.Pid))
            throw new Exception($"Failed to spawn service: {identity}");
        return reference;
    }
}
