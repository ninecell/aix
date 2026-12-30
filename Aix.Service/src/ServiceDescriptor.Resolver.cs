using System.Reflection;
using Aix.Core;
using Aix.Conf;

namespace Aix.Service;

public sealed partial record ServiceDescriptor
{
    // 从服务类 T 的声明中读取服务描述。
    public static ServiceDescriptor Resolve<T>() where T : Service => Resolve(typeof(T));

    // 读取并校验指定类型的服务声明，缺少声明时抛出异常。
    public static ServiceDescriptor Resolve(Type type)
    {
        var attr = type.GetCustomAttributesData().SingleOrDefault(a => a.AttributeType == typeof(ServiceDescriptorAttribute))
                   ?? throw new Exception($"Type '{type.FullName}' is not a service: missing service descriptor");
        return Resolve(type, attr, typeof(Section));
    }

    // 使用已找到的服务特性生成描述，在程序集被选中后才校验服务声明。
    // 注意：类型、特性和配置节基类必须来自同一反射上下文。
    internal static ServiceDescriptor Resolve(Type type, CustomAttributeData attr, Type sectionType)
    {
        var kind = (string?)attr.ConstructorArguments[0].Value;
        if (string.IsNullOrWhiteSpace(kind) || kind.Any(char.IsWhiteSpace))
            throw new Exception($"Invalid service kind: {type.FullName}");

        // 元数据只包含显式赋值的参数，省略的参数沿用框架特性的默认值。
        var defaults = new ServiceDescriptorAttribute(kind);
        var descriptor = new ServiceDescriptor
        {
            Kind = kind,
            AssemblyName = type.Assembly.GetName().Name!,
            ClassName = type.FullName!,
            Amount = defaults.Amount,
            Weight = defaults.Weight
        };
        foreach (var arg in attr.NamedArguments)
            ReadArgument(descriptor, arg, sectionType);

        if (descriptor.Amount < 0)
            throw new Exception($"Invalid service amount: {type.FullName}");
        if (descriptor.Weight < 1)
            throw new Exception($"'Weight' must be at least 1, service '{type.FullName}'");
        return descriptor;
    }

    // 解析服务声明中的一个具名参数，并校验配置类型。
    private static void ReadArgument(ServiceDescriptor descriptor, CustomAttributeNamedArgument arg, Type sectionType)
    {
        var value = arg.TypedValue.Value;
        switch (arg.MemberName)
        {
            case nameof(ServiceDescriptorAttribute.Amount):
                descriptor.Amount = (int)value!;
                break;
            case nameof(ServiceDescriptorAttribute.Weight):
                descriptor.Weight = (long)value!;
                break;
            case nameof(ServiceDescriptorAttribute.Depends):
                descriptor.Depends = value is null ? [] : ReadDepends((IList<CustomAttributeTypedArgument>)value, descriptor.Kind);
                break;
            case nameof(ServiceDescriptorAttribute.Conf):
                // 描述不保存配置类型，避免长期引用扫描时的程序集。
                if (value is Type conf && !sectionType.IsAssignableFrom(conf))
                    throw new Exception($"Invalid service config: {descriptor.ClassName}");
                break;
        }
    }

    // 读取服务依赖列表并检查每个名称是否有效。
    private static string[] ReadDepends(IList<CustomAttributeTypedArgument> items, string service)
    {
        var depends = new string[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Value is not string kind || string.IsNullOrWhiteSpace(kind) || kind.Any(char.IsWhiteSpace))
                throw new Exception($"Invalid service dependency: {service}");
            depends[i] = kind;
        }
        return depends;
    }
}
