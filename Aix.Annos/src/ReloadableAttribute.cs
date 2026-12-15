namespace Aix.Annos;

// 标记 class/field 是热更陷阱，仅在框架开发期用来记录
// 没有任何实际意义

[AttributeUsage(AttributeTargets.All)]
public class ReloadableAttribute(bool Value) : Attribute
{
    public required string Tips { get; init; }
}
