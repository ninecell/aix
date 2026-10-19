using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Core.Service;

/// <summary>
/// 服务元数据(从 ServiceAttribute 中提取，运行时创建)。
/// 描述 service 类本身的属性；单个实例的 identity 与地址不在其中——
/// 它们属于运行期实例，由激活流程在实例出生时分配。
/// 热更安全，不会 keep 住业务层的类型。
/// </summary>
public readonly struct Meta(string kind)
{
    private static ConcurrentDictionary<string, Meta> Cache = new();

    #region Properties

    /// <summary>
    /// 服务类型。
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// 服务实例数量。
    /// 0: 不限，1: 单例，大于1: 多实例。
    /// </summary>
    public int Amount { get; init; }

    /// <summary>
    /// 本服务依赖的服务类型。
    /// 没有依赖时是空数组，不会是 null。
    /// </summary>
    public string[]? Depends { get; init; }

    /// <summary>
    /// 服务实例启动权重，在服务编排时才赋值
    /// </summary>
    public int Weight { get; init; }

    #endregion


    #region static methods

    // 获取指定 service 类型的元数据；每次都从 [Service] 特性现解析。
    public static Meta Resolve(Type type)
    {
        var attr = type.GetCustomAttribute<ServiceAttribute>(inherit: false);
        if (attr is null)
        {
            throw new InvalidOperationException(
                $"Type '{type.FullName}' is not a service: the [Service] attribute is missing.");
        }

        if (string.IsNullOrWhiteSpace(attr.Kind))
        {
            throw new InvalidOperationException(
                $"Service '{type.FullName}' has an invalid Kind: it is null or whitespace.");
        }

        var m = new Meta
        {
            Kind = attr.Kind,
            Amount = attr.Amount,
            Depends = attr.Depends ?? [],
            Weight = 0
        };
        // TODO 在哪里判断不同 class 使用了相同的 kind?
        Cache.TryAdd(m.Kind, m);
        return m;
    }

    public static Meta? Get(string kind)
    {
        Cache.TryGetValue(kind, out var meta);
        return meta;
    }

    #endregion


    #region instance methods

    public bool IsSingleton() => Amount == Amounts.Singleton;

    #endregion
}
