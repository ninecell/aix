// 各检查工具共用同一份规则定义，避免编号和诊断文字各写一遍。

namespace Aix.Hot;

public enum Severity
{
    // 已确定违反热更约束，禁止使用。
    Forbidden,

    // 需要进一步检查或特殊处理，不能仅凭写法判定无法热更。
    Attention
}

// 代码热更约束规则
public readonly record struct Rule(
    // 规则编号，唯一
    string Id,
    // 规则名称
    string Title,
    // 命中时提示开发者如何处理
    string Message,
    // 这种写法对热更的具体影响
    string Impact,
    // 严重程度
    Severity Severity);
