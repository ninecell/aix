namespace Aix.Core;

// 将一个类(一般是 Data Class)/字段/属性标记为临时的
// 可以在 热更/存盘 等业务中用于判断数据是否要保留

[AttributeUsage(AttributeTargets.Class
                | AttributeTargets.Field
                | AttributeTargets.Property,
    Inherited = false)]
public class TransientAttribute : Attribute
{
}
