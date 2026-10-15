namespace Aix.Core.Service;

/// <summary>
/// 服务元数据(从 ServiceAttribute 中提取，运行时创建)。
/// </summary>

public struct ServiceMeta
{
    /// <summary>
    /// 服务类型。
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// 服务实例唯一标识。
    /// </summary>
    public required string Identity { get; init; }

    /// <summary>
    /// 服务实例数量。
    /// 0: 不限，1: 单例，大于1: 多实例。
    /// </summary>
    public int Amount { get; init; }

    /// <summary>
    /// 本服务依赖的服务类型。
    /// </summary>
    public string[]? Depends { get; init; }


    /// <summary>
    /// 服务实例地址。
    /// </summary>
    public required string Address { get; init; }
}
