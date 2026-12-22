namespace Aix.Core;

/// <summary>
///     用来将一个 `普通类` 声明为 `Service`。
///     在 Aix 框架中，每个`服务`都是一个 `proto.Actor` 实例。
///     `actor`是 `Service` 运行时容器，每个 `actor message` 会由 `ServiceDispatcher` 投递给对应的 `Service` 进行处理
///     注意：为了更好的支持热更, 需要每个`Service`不能被实例化
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ServiceDescriptorAttribute(string kind) : Attribute
{
    /// <summary>
    ///     服务类型。
    ///     唯一，不允许两个不同的 service class 使用同一个 kind。
    /// </summary>
    public string Kind { get; } = kind;

    /// <summary>
    ///     本服务依赖的服务类型，只能依赖单例服务。
    /// </summary>
    public string[]? Depends { get; init; }

    /// <summary>
    ///     服务实例数量。
    ///     0: 不限，1: 单例，大于1: 多实例。
    /// </summary>
    public int Amount { get; init; } = DefaultAmount;

    // 元数据中只有显式写出的参数，扫描时也要使用相同的默认值。
    private const int DefaultAmount = 1;
    private const long DefaultWeight = 1;

    // 启动顺序权重(累计的种子):依赖它的服务会把这个数吃进自己的累计,累计大的先起。
    // 权重是启动顺序的唯一指标,默认 1、最小 1:负数/零会把自己排到依赖前面,门口就拒
    public long Weight { get; init; } = DefaultWeight;

    // 本服务的配置参数, 类型为 Aix.Config > Section 子类
    // 比如: database 服务，需要不少参数来进行配置
    public Type? Conf { get; init; }
}
