using System.Reflection;
using Aix.Conf;

namespace Aix.Core.Service;

public readonly partial struct Meta
{
    public static Meta Resolve<T>(bool? save = false)
    {
        return Resolve(typeof(T), save);
    }

    // 只读声明时不要求能创建实例。
    public static Meta Resolve(Type type)
    {
        var attr = type.GetCustomAttribute<ServiceAttribute>(false)
                   ?? throw new Exception($"Type '{type.FullName}' is not a service: the [Service] attribute is missing.");
        return FromAttribute(type, attr);
    }

    public static Meta Resolve(Type type, bool? save)
    {
        var meta = Resolve(type);
        return save == true ? Register(meta) : meta;
    }

    internal static Meta FromAttribute(Type type, ServiceAttribute attr)
    {
        if (string.IsNullOrWhiteSpace(attr.Kind))
            throw new Exception(
                $"'Kind' cannot be whitespace, service '{type.FullName}'");

        // kind 是字典键也是展示键(启动顺序表按空白对齐),内嵌空白没有正当用途,门口拦下
        if (attr.Kind.Any(char.IsWhiteSpace))
            throw new Exception(
                $"'Kind' cannot be whitespace, service '{type.FullName}'");

        if (attr.Amount < 0)
            throw new Exception($"'Amount' must be at least 0, service '{type.FullName}'");

        // 权重是启动顺序的唯一指标:种子 ≥ 1 才能保证被依赖方的累计严格大于依赖方,
        // 负数/零会排到依赖前面去,门口拦下
        if (attr.Weight < 1)
            throw new Exception(
                $"'Weight' must be at least 1, service '{type.FullName}'");

        // Conf should be Section type
        var cnf = attr.Conf;
        if (cnf is not null && !typeof(Section).IsAssignableFrom(cnf))
            throw new Exception(
                $"'Conf' must implement '{typeof(Section).FullName}', service '{type.FullName}'"
            );
        return new Meta(type, attr);
    }
}
