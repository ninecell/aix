namespace Aix.Core.Service;

// 用来标记某个 service 实例的成员字段
// 需要被当做运行时数据,在热更时特殊处理,避免丢失

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class StateFieldAttribute : Attribute
{
    // 字段顺序 Id, 一旦定义不可改变
    // 否则在处理时会导致数据错位!!
    // 如果字段被删除了,那它之前占的 id 要留空,不能复用
    public required int Id { get; init; }
}
