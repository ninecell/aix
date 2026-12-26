namespace Aix.Service;

// 记录服务的实现位置、实例数、依赖和启动权重。

public sealed partial record ServiceDescriptor
{
    // 唯一标识服务种类的名称。
    public required string Kind { get; init; }

    // 服务实现所在程序集的简单名称。
    public required string AssemblyName { get; init; }

    // 服务实现类的完整类型名。
    public required string ClassName { get; init; }

    // 声明的实例数，1 表示单例，0 表示不限定数量。
    public int Amount { get; set; }

    // 本服务依赖的单例服务的 Kind 列表。
    public string[] Depends { get; set; } = [];

    // 计算服务启动顺序时使用的初始权重。
    public long Weight { get; set; }

    // 判断服务是否声明为单例。
    public bool IsSingleton()
    {
        return Amount == 1;
    }

    // 判断两份描述是否代表同一种服务，只比较 Kind。
    public bool Equals(ServiceDescriptor? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Kind == other.Kind;
    }

    // 按服务种类计算哈希值，与相等判断一致。
    public override int GetHashCode()
    {
        return Kind.GetHashCode();
    }
}
