namespace Aix.Core;

/// <summary>
///     将类声明为服务，指定服务名称、依赖、实例数和启动权重。
///     注意：服务类必须继承 Service，能直接实例化，并提供公共无参构造函数。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ServiceDescriptorAttribute(string kind) : Attribute
{
    /// <summary>
    ///     标识服务种类的唯一名称。
    ///     注意：名称不能为空或包含空白字符，多个服务类不能使用同一名称。
    /// </summary>
    public string Kind { get; } = kind;

    /// <summary>
    ///     列出本服务依赖的单例服务的 Kind。
    ///     说明：启动清单中显式指定的依赖会替换此列表，空数组表示取消全部依赖。
    /// </summary>
    public string[]? Depends { get; init; }

    /// <summary>
    ///     声明服务实例数，默认为 1（单例）。
    ///     说明：大于 1 表示多实例，0 表示不限定数量。列入自动启动清单的服务必须指定正数。
    /// </summary>
    public int Amount { get; init; } = DefaultAmount;

    // 未指定实例数时按单例处理。
    private const int DefaultAmount = 1;
    // 未指定启动权重时使用的初始值。
    private const long DefaultWeight = 1;

    // 指定计算启动顺序时使用的初始权重，最小值和默认值均为 1。
    // 说明：启动清单为此服务指定权重时，使用清单中的值。
    // 说明：服务的累计权重还包括所有直接依赖它的服务的累计权重，累计权重越大越先启动。
    public long Weight { get; init; } = DefaultWeight;

    // 指定服务需要的配置节类型，未指定表示不需要配置。
    // 注意：配置类型须继承 Aix.Conf.Section，并提供公共无参构造函数。
    // 注意：创建或更新服务时，main 配置空间中必须已有对应配置节并通过校验。
    public Type? Conf { get; init; }
}
