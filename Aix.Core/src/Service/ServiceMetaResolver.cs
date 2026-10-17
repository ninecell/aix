using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Core.Service;

/// <summary>
/// 从 service 类型的 [Service] 特性里提取 ServiceMeta，提取完就缓存。
/// 反射只发生在每个类型的第一次获取，之后都走缓存；
/// 特性缺失或内容非法时立刻抛异常，把问题挡在启动阶段而不是运行中。
/// </summary>
internal static class ServiceMetaResolver
{
    private static readonly ConcurrentDictionary<Type, ServiceMeta> Cache = new();

    /// <summary>
    /// 获取指定 service 类型的元数据；第一次访问时提取并缓存。
    /// </summary>
    /// <param name="type">service class type</param>
    /// <exception cref="InvalidOperationException">
    /// type 没有 [Service] 特性，或特性的 Kind 为空白、Amount 为负数。
    /// </exception>
    public static ServiceMeta Resolve(Type type)
    {
        if (Cache.TryGetValue(type, out var meta))
        {
            return meta;
        }

        var attribute = type.GetCustomAttribute<ServiceAttribute>(inherit: false);
        if (attribute is null)
        {
            throw new InvalidOperationException(
                $"Type '{type.FullName}' is not a service: the [Service] attribute is missing.");
        }

        if (string.IsNullOrWhiteSpace(attribute.Kind))
        {
            throw new InvalidOperationException(
                $"Service '{type.FullName}' has an invalid Kind: it is null or whitespace.");
        }

        if (attribute.Amount < 0)
        {
            throw new InvalidOperationException(
                $"Service '{type.FullName}' has an invalid Amount '{attribute.Amount}': it must be 0 or greater.");
        }

        meta = new ServiceMeta
        {
            Kind = attribute.Kind,
            Amount = attribute.Amount,
            Depends = attribute.Depends ?? [],
        };

        // 并发下以先入缓存的那份为准，保证全进程读到同一份数据引用。
        Cache.TryAdd(type, meta);
        return Cache[type];
    }
}
