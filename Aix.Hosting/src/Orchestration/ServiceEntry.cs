namespace Aix.Hosting.Orchestration;

// 描述节点要启动的一种服务，用于确定启动顺序和实例数。
// 说明：用名称而非类型标识服务，以免长期保留的启动清单阻止业务程序集卸载。
public sealed class ServiceEntry
{
    // 按服务名称创建编排条目。
    public ServiceEntry(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            throw new Exception("kind is required");
        Kind = kind;
    }

    // 服务登记时使用的名称。
    public string Kind { get; }

    // 该服务启动前需要先启动的单例服务名称。
    // 说明：编排时为 null 表示沿用声明，空数组表示取消依赖；排序后的清单记录实际使用的依赖。
    public string[]? Depends { get; internal set; }

    // 决定服务启动顺序的权重。
    // 说明：编排时可指定不小于 1 的自身权重，为 null 时沿用服务声明值。
    // 排序后的清单记录累计权重，累计权重越大越先启动。
    public long? Weight { get; internal set; }

    // 该服务要启动的实例数。
    // 说明：补齐依赖时从服务声明中读取，不能通过编排条目覆盖。
    public int? Amount { get; internal set; }

    // 允许在服务清单中直接用名称代替条目，依赖和权重沿用服务声明。
    public static implicit operator ServiceEntry(string kind)
    {
        return new ServiceEntry(kind);
    }
}
