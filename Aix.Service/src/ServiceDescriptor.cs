namespace Aix.Service;

// 服务静态属性, 从 [ServiceDescriptor] 解析而来

public sealed partial record ServiceDescriptor
{
    // 服务类型
    public required string Kind { get; init; }

    // 程序集名称
    public required string AssemblyName { get; init; }

    // 对应模块类名
    public required string ClassName { get; init; }

    // 服务实例数量
    public int Amount { get; set; }

    // 依赖的服务
    public string[] Depends { get; set; } = [];

    // 启动权重
    public long Weight { get; set; }

    public bool IsSingleton()
    {
        return Amount == 1;
    }

    public bool Equals(ServiceDescriptor? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Kind == other.Kind;
    }

    public override int GetHashCode()
    {
        return Kind.GetHashCode();
    }
}
