using System.Reflection;
using Aix.Core;
using Aix.Conf;

namespace Aix.Service;

public sealed partial record ServiceDescriptor
{
    public static ServiceDescriptor Resolve<T>() where T : Service => Resolve(typeof(T));

    public static ServiceDescriptor Resolve(Type type)
    {
        return TryResolve(type, typeof(ServiceDescriptorAttribute), typeof(Section))
               ?? throw new Exception($"Type '{type.FullName}' is not a service: missing service descriptor");
    }

    // 扫描时三个类型都来自同一个元数据上下文，不能和执行环境中的 typeof 混用。
    internal static ServiceDescriptor? TryResolve(Type type, Type attributeType, Type sectionType)
    {
        var attr = type.GetCustomAttributesData().SingleOrDefault(a => a.AttributeType == attributeType);
        if (attr is null) return null;

        var kind = (string?)attr.ConstructorArguments[0].Value;
        if (string.IsNullOrWhiteSpace(kind) || kind.Any(char.IsWhiteSpace))
            throw new Exception($"Invalid service kind: {type.FullName}");

        // 只读框架自己的默认值，不实例化扫描到的业务注解。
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
                // 配置类型只用于核对声明，不随描述留在登记表里。
                if (value is Type conf && !sectionType.IsAssignableFrom(conf))
                    throw new Exception($"Invalid service config: {descriptor.ClassName}");
                break;
        }
    }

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
