namespace Aix.Core;

// 记录代码在热更新时需要注意的问题。
// 说明：此标记只供阅读，不参与运行时判断。

[AttributeUsage(AttributeTargets.All)]
public class ReloadableAttribute(bool Value) : Attribute
{
    // 说明热更新的限制或处理建议。
    public required string Tips { get; init; }
}
