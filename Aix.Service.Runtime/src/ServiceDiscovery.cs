using Aix.Alc;
using Aix.Core;
using Aix.Conf;

namespace Aix.Service.Runtime;

// 从扫描结果中按名称查找服务，汇总选中程序集里的服务描述。
// 注意：索引中的类型依赖扫描结果。释放 TypeSnapshot 后只能使用已取得的服务描述。
internal sealed class ServiceDiscovery
{
    private readonly Type _attribute;
    private readonly Type _section;
    private readonly Type _service;
    private readonly Dictionary<string, List<Type>> _byAssembly = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Type>> _byKind = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceDescriptor> _selected = new(StringComparer.Ordinal);

    // 从元数据建立服务名称和程序集的索引，不执行服务代码。
    internal ServiceDiscovery(TypeSnapshot types)
    {
        _attribute = types.Resolve<ServiceDescriptorAttribute>();
        _section = types.Resolve<Section>();
        _service = types.Resolve<Service>();
        foreach (var type in types)
        {
            var attr = type.GetCustomAttributesData().SingleOrDefault(a => a.AttributeType == _attribute);
            if (attr is null) continue;
            var name = type.Assembly.GetName().Name ?? throw new Exception("Missing service assembly name");
            if (!_byAssembly.TryGetValue(name, out var declarations)) _byAssembly.Add(name, declarations = []);
            declarations.Add(type);
            if (attr.ConstructorArguments[0].Value is not string kind) continue;
            if (!_byKind.TryGetValue(kind, out var matches)) _byKind.Add(kind, matches = []);
            matches.Add(type);
        }
    }

    // 已选中程序集中的全部服务描述，包括未列入启动清单的服务。
    // 说明：这是随选择结果更新的只读视图，选中服务并不等于已向运行时登记。
    internal IDictionary<string, ServiceDescriptor> Selected => _selected.AsReadOnly();

    // 按服务种类返回对应的描述，未找到时返回 null，找到多个声明时抛出异常。
    // 注意：首次选中某个程序集时，会一并校验并收录其中的其他服务。
    internal ServiceDescriptor? Resolve(string kind)
    {
        if (!_byKind.TryGetValue(kind, out var matches)) return null;
        if (matches.Count > 1)
            throw new Exception($"Duplicate service kind '{kind}': {Describe(matches[0])} and {Describe(matches[1])}");
        if (!_selected.ContainsKey(kind)) Include(matches[0].Assembly.GetName().Name!);
        return _selected[kind];
    }

    // 校验指定程序集中的全部服务，将描述加入已选列表。
    internal void Include(string assemblyName)
    {
        if (!_byAssembly.Remove(assemblyName, out var declarations)) return;
        foreach (var type in declarations)
        {
            // 索引只收录带有服务声明的类型。
            var descriptor = ServiceDescriptor.TryResolve(type, _attribute, _section)!;
            CheckShape(type, _service);
            if (_selected.TryAdd(descriptor.Kind, descriptor)) continue;
            var old = _selected[descriptor.Kind];
            throw new Exception($"Duplicate service kind '{descriptor.Kind}': " +
                                $"{old.AssemblyName}:{old.ClassName} and {Describe(type)}");
        }
    }

    // 校验扫描结果中的全部服务，返回按服务种类索引的描述表。
    internal static IDictionary<string, ServiceDescriptor> Discover(TypeSnapshot types)
    {
        var discovery = new ServiceDiscovery(types);
        foreach (var name in discovery._byAssembly.Keys.ToArray()) discovery.Include(name);
        return discovery.Selected;
    }

    private static string Describe(Type type) => $"{type.Assembly.GetName().Name}:{type.FullName}";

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
