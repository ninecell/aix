using System.Reflection;

namespace Aix.Core.Service;

/// <summary>
/// 描述服务类本身：kind、实例数量、依赖 等信息，每个 Service Class 一份
/// service 实例信息见 <see cref="Reference"/>
/// </summary>
internal static class MetaResolver
{
    // 不做缓存：以业务 Type 为键的静态缓存会一直拽住业务程序集，
    // 热更换版时旧的 AssemblyLoadContext 永远卸不掉（框架只持冷引用）。
    // 若日后 New 路径的反射开销成为问题，升级方向是 ConditionalWeakTable，不是字典。

    /// <summary>
    /// 获取指定 service 类型的元数据；每次都从 [Service] 特性现解析。
    /// </summary>
    /// <param name="type">service class type</param>
    /// <exception cref="InvalidOperationException">
    /// type 没有 [Service] 特性，或特性的 Kind 为空白、Amount 为负数。
    /// </exception>
    public static Meta Resolve(Type type)
    {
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

        return new Meta
        {
            Kind = attribute.Kind,
            Amount = attribute.Amount,
            Depends = attribute.Depends ?? []
        };
    }
}
