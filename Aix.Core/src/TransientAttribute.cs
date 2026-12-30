namespace Aix.Core;

// 标记不需要长期保留的类、字段或属性。
// 注意：默认状态迁移不检查此标记。自定义迁移或保存数据时可据此跳过临时数据。

[AttributeUsage(AttributeTargets.Class
                | AttributeTargets.Field
                | AttributeTargets.Property,
    Inherited = false)]
public class TransientAttribute : Attribute
{
}
