namespace Aix.Core.Service;

/// <summary>
/// 用来将一个 `静态类` 声明为服务。
/// </summary>

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ServiceAttribute : Attribute
{

    /// <summary>
    /// 服务类型。
    /// 唯一，不允许两个不同的 service class 使用同一个 kind。
    /// </summary>
    public required string Kind { get; init; }


    /// <summary>
    /// 本服务依赖的服务类型，只能依赖单例服务。
    /// </summary>
    public string[]? Depends { get; init; }


    /// <summary>
    /// 服务实例数量。
    /// 0: 不限，1: 单例，大于1: 多实例。
    /// </summary>
    public int Amount { get; init; } = 0;
}
