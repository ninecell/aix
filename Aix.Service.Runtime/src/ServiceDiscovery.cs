using System.Reflection;
using Aix.Alc;
using Aix.Core;
using Aix.Conf;

namespace Aix.Service.Runtime;

// 从扫描结果中按名称查找服务，汇总选中程序集里的服务描述。
// 注意：索引中的类型依赖检查器。释放检查器后只能使用已取得的服务描述。
internal sealed class ServiceDiscovery
{
    private readonly Type _section;
    private readonly Type _service;
    // 保留已读出的特性数据，选中程序集时直接校验，无需再次查找声明。
    private readonly Dictionary<string, List<(Type Type, CustomAttributeData Attribute)>> _byAssembly =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Type>> _byKind = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceDescriptor> _selected = new(StringComparer.Ordinal);

    // 从元数据建立服务名称和程序集的索引，不执行服务代码。
    internal ServiceDiscovery(TypeInspector inspector)
    {
        _section = inspector.Resolve<Section>();
        _service = inspector.Resolve<Service>();
        foreach (var (type, attr) in inspector.TypesWithAttribute<ServiceDescriptorAttribute>())
        {
            var name = type.Assembly.GetName().Name ?? throw new Exception("Missing service assembly name");
            if (!_byAssembly.TryGetValue(name, out var declarations)) _byAssembly.Add(name, declarations = []);
            declarations.Add((type, attr));
            if (attr.ConstructorArguments[0].Value is not string kind) continue;
            if (!_byKind.TryGetValue(kind, out var matches)) _byKind.Add(kind, matches = []);
            matches.Add(type);
        }
    }

    // 已选中程序集中的全部服务描述，包括未列入启动清单的服务。
    // 说明：这是随选择结果更新的只读视图，选中服务并不等于已向运行时登记。
    internal IDictionary<string, ServiceDescriptor> Selected => _selected.AsReadOnly();

    // 按种类查找服务描述，首次选中其程序集时一并校验并收录其中的所有服务。
    // 说明：未找到时返回 null，同一种服务有多个声明时抛出异常。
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
        if (!_byAssembly.TryGetValue(assemblyName, out var declarations)) return;
        // 整个程序集校验成功后再更新已选列表，失败时仍能按原声明重试。
        var pending = new Dictionary<string, ServiceDescriptor>(declarations.Count, StringComparer.Ordinal);
        foreach (var (type, attr) in declarations)
        {
            var descriptor = ServiceDescriptor.Resolve(type, attr, _section);
            CheckShape(type, _service);
            if (_selected.TryGetValue(descriptor.Kind, out var old) || pending.TryGetValue(descriptor.Kind, out old))
                throw new Exception($"Duplicate service kind '{descriptor.Kind}': " +
                                    $"{old.AssemblyName}:{old.ClassName} and {Describe(type)}");
            pending.Add(descriptor.Kind, descriptor);
        }
        foreach (var (kind, descriptor) in pending) _selected.Add(kind, descriptor);
        _byAssembly.Remove(assemblyName);
    }

    // 校验扫描结果中的全部服务，返回按服务种类索引的描述表。
    internal static IDictionary<string, ServiceDescriptor> Discover(TypeInspector inspector)
    {
        var discovery = new ServiceDiscovery(inspector);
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
