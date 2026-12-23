namespace Aix.Service.Runtime;

internal static class ServiceSystem
{
    private static readonly Lock Gate = new();
    private static bool _started;

    internal static void Start(IDictionary<string, ServiceDescriptor> descriptors,
        Func<string, Alc.AssemblyPlan> assemblies)
    {
        lock (Gate)
        {
            if (_started) throw new InvalidOperationException("Service system already started");
            ServiceRegistry.RegisterDescriptors(descriptors, assemblies);
            var factory = new ServiceFactory();
            Service.SetFactory(factory);
            _started = true;
        }
    }
}
