namespace Aix.Core;

// 标记热更新时需要保留状态的实例字段或属性。
// 说明：默认迁移按新版本标记的可写成员名查找旧值，旧成员不必有此标记。
// 注意：旧版已标记的可读成员若在新版中被删除、取消标记或改为只读，默认迁移会失败。
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class StatefulAttribute : Attribute
{
    // 指定状态成员的固定编号。
    // 注意：编号一经分配不要更改，删除成员后也不要复用。默认迁移按名称匹配，不使用 Id。
    public required int Id { get; init; }
}
