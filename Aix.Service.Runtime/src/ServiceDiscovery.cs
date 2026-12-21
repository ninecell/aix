using Aix.Alc;
using Aix.Annos;
using Aix.Conf;

namespace Aix.Service.Runtime;

internal static class ServiceDiscovery
{
    // 先读声明再检查服务类型，不能先过滤掉标了注解但没继承 Service 的类。
    internal static IDictionary<string, ServiceDescriptor> Discover(TypeSnapshot types)
    {
        var attribute = types.Resolve<ServiceDescriptorAttribute>();
        var section = types.Resolve<Section>();
        var service = types.Resolve<Service>();
        var descriptors = new Dictionary<string, ServiceDescriptor>();
        foreach (var type in types)
        {
            var descriptor = ServiceDescriptor.TryResolve(type, attribute, section);
            if (descriptor is null) continue;
            CheckShape(type, service);
            if (descriptors.TryAdd(descriptor.Kind, descriptor)) continue;
            var old = descriptors[descriptor.Kind];
            throw new Exception($"Duplicate service kind '{descriptor.Kind}': " +
                                $"{old.AssemblyName}:{old.ClassName} and {descriptor.AssemblyName}:{descriptor.ClassName}");
        }
        return descriptors.AsReadOnly();
    }

    private static void CheckShape(Type type, Type service)
    {
        if (!service.IsAssignableFrom(type))
            throw new Exception($"Service must derive from {service.FullName}: {type.FullName}");
        if (type.IsAbstract || type.ContainsGenericParameters)
            throw new Exception($"Service must be a concrete class: {type.FullName}");
        if (type.GetConstructor(Type.EmptyTypes) is null)
            throw new Exception($"Service has no public parameterless constructor: {type.FullName}");
    }
}
