using Proto;

namespace Aix.Service.Runtime;

internal sealed class ServiceFactory : IServiceFactory
{
    private readonly ActorSystem _actorSystem = new();

    public IServiceReference New(string kind, ServiceIdentity? identity = null)
    {
        var descriptor = ServiceRegistry.GetDescriptor(kind)
                         ?? throw new Exception($"Service not registered: {kind}");

        identity ??= ServiceIdentity.Next(descriptor);

        return Spawn(descriptor, identity);
    }

    private IServiceReference Spawn(ServiceDescriptor descriptor, ServiceIdentity identity)
    {
        var kind = descriptor.Kind;

        if (ServiceRegistry.Exists(kind, identity))
            throw new Exception($"Service already exists: {kind}.{identity.Value}");

        var props = Props.Empty
            .WithProducer((_, ctx) =>
                new ServiceRuntime(kind, identity, ctx))
            .WithMailbox(MailboxProducer.Create);

        var pid = _actorSystem.Root.Spawn(props);

        var reference = ServiceRegistry.Get(kind, identity);

        if (reference is null || !pid.Equals(reference.Pid))
            throw new Exception(
                $"Failed to spawn service: {kind}.{identity.Value}");

        return reference;
    }
}
