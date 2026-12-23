using System.Reflection;
using Aix.Alc;
using Aix.Conf;
using Aix.Core;

namespace Aix.Service.Runtime;

// 一个服务实例的一代业务环境。地址和邮箱属于 Actor，不随本对象一起释放。
internal sealed partial class ServiceRuntime : IDisposable
{
    private readonly AssemblyContext _context;
    private Service? _service;

    private ServiceRuntime(AssemblyContext context, Service service)
    {
        _context = context;
        _service = service;
        _handlers = BuildHandlers(service.GetType());
    }

    internal Service Service => _service ?? throw new ObjectDisposedException(nameof(ServiceRuntime));
    internal long ContextId => _context.Id;

    private bool _replaced;

    internal static ServiceRuntime Create(ServiceDefinition definition, IServiceContext context,
        long instanceId, long generation)
    {
        var id = context.Identity;
        var alc = ContextRegistry.CreateService($"{id.Kind}:{id.Uid}", instanceId, generation, definition.Assemblies);
        return Load(definition.Descriptor, context, alc, null);
    }

    internal ServiceRuntime Prepare(ServiceDefinition definition, IServiceContext context, long generation)
    {
        var previous = Service;
        var alc = ContextRegistry.CreateServiceCandidate(_context, generation, definition.Assemblies);
        return Load(definition.Descriptor, context, alc, previous);
    }

    internal void Replace(ServiceRuntime previous)
    {
        _context.ReplaceService(previous._context);
        previous._replaced = true;
    }

    private static ServiceRuntime Load(ServiceDescriptor descriptor, IServiceContext context, AssemblyContext alc, Service? previous)
    {
        var id = context.Identity;
        try
        {
            var assembly = alc.LoadFromAssemblyName(new AssemblyName(descriptor.AssemblyName));
            var type = assembly.GetType(descriptor.ClassName, throwOnError: true)!;
            var attr = type.GetCustomAttribute<ServiceDescriptorAttribute>();
            if (attr is null || attr.Kind != id.Kind || descriptor.Kind != id.Kind || !typeof(Service).IsAssignableFrom(type))
                throw new Exception($"Service entry mismatch: {descriptor.ClassName}");
            var instance = previous is null ? Activator.CreateInstance(type) : previous.MigrateTo(type);
            if (instance is not Service service || service.GetType() != type || ReferenceEquals(service, previous))
                throw new InvalidOperationException($"Invalid service instance: {type.FullName}");
            service.Setup(context);
            CheckConfig(attr);
            return new ServiceRuntime(alc, service);
        }
        catch
        {
            alc.Dispose();
            throw;
        }
    }

    private static void CheckConfig(ServiceDescriptorAttribute attr)
    {
        if (attr.Conf is not { } type) return;
        if (!Config.Space("main").TryGet(type, out var value) || value is not Section section)
            throw new ConfigException($"Service config not found: {attr.Kind}. {((Section)Activator.CreateInstance(type)!).Sample()}");
        if (!section.Validate(out var messages))
            throw new ConfigException($"Service config invalid: {attr.Kind}. {string.Join("; ", messages)}");
    }

    public void Dispose()
    {
        if (_service is null) return;
        _handlers.Clear();
        _service = null;
        // 替换时已经在登记锁内开始退役；现在才释放最后的交接凭证。
        if (_replaced) _context.Release();
        else _context.Dispose();
    }
}
