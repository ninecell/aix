namespace Aix.Service.Runtime;

// 负责一次性启用服务定义和实例工厂。
internal static class ServiceSystem
{
    // 防止多个线程同时启动服务系统。
    private static readonly Lock Gate = new();
    // 表示服务定义和工厂是否已设置完成。
    private static bool _started;

    // 发布服务定义并设置实例工厂，重复启动时抛出异常。
    // 说明：此步骤不创建或初始化具体服务实例。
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
