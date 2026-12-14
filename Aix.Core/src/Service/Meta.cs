using Aix.Core.Reloading;

namespace Aix.Core.Service;

[Reloadaware(Tips = "不能被 proto.Actor 底层持有")]
public readonly partial struct Meta : IEquatable<Meta>
{
    // 服务类型。
    public string Kind { get; init; }

    public bool Reloadable { get; init; }

    // service class type
    [Reloadaware(Tips = "会Keep住旧的ALC")] public Type Class { get; init; }

    // 服务的配置对象类型
    public Type? Conf { get; init; }

    // 服务实例数量。
    // 0: 不限，1: 单例，大于1: 多实例。
    public int Amount { get; init; }

    // 本服务依赖的服务类型。
    // 没有依赖时是空数组，不会是 null。
    public string[] Depends { get; init; }

    // 启动顺序权重的种子,来自 [Service(Weight)] 的声明(最小 1);算累计时被依赖方吃进去
    public long Weight { get; init; }


    private Meta(Type @class, ServiceAttribute attr)
    {
        Class = @class;
        Amount = attr.Amount;
        Kind = attr.Kind;
        Conf = attr.Conf;
        Depends = attr.Depends ?? [];
        Weight = attr.Weight;
        Reloadable = attr.Reloadable;
    }

    public bool IsSingleton()
    {
        return Amount == Amounts.Singleton;
    }

    public bool Equals(Meta other)
    {
        return Kind == other.Kind && Class == other.Class;
    }

    public override bool Equals(object? obj)
    {
        return obj is Meta other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, Class);
    }

    public static bool operator ==(Meta left, Meta right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(Meta left, Meta right)
    {
        return !left.Equals(right);
    }

    public override string ToString()
    {
        return $"kind:{Kind}, class:{Class}";
    }
}
