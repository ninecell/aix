using Aix.Alc;
using Aix.Core;
using Aix.Conf;

namespace Aix.Service.Runtime;

// 从程序集的类型信息中发现服务并校验声明。
internal static class ServiceDiscovery
{
    // 按服务种类汇总有效的服务描述，发现重复名称时报告两个实现的位置。
    internal static IDictionary<string, ServiceDescriptor> Discover(TypeSnapshot types)
    {
        var attribute = types.Resolve<ServiceDescriptorAttribute>();
        var section = types.Resolve<Section>();
        var service = types.Resolve<Service>();
        var descriptors = new Dictionary<string, ServiceDescriptor>();
        foreach (var type in types)
        {
            // 先检查是否声明了服务，避免把未继承 Service 的错误声明当作普通类跳过。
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

    // 检查服务类能否直接实例化，以及是否提供公共无参构造函数。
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
