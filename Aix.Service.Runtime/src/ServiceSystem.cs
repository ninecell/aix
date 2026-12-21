namespace Aix.Service.Runtime;

internal static class ServiceSystem
{
    private static readonly Lock Gate = new();
    private static bool _started;

    internal static void Start(IDictionary<string, ServiceDescriptor> descriptors)
    {
        lock (Gate)
        {
            if (_started) throw new InvalidOperationException("Service system already started");
            var factory = new ServiceFactory();
            ServiceRegistry.RegisterDescriptors(descriptors);
            Service.SetFactory(factory);
            _started = true;
        }
    }
}
