using Aix.Hot;
using Microsoft.CodeAnalysis;

// 将热更规则转换为 Roslyn 诊断描述。

namespace Aix.Analyzer;

internal static class RuleExtensions
{
    // 返回沿用规则编号、处理建议和影响说明的诊断描述。
    // 说明：诊断默认启用，禁止项对应错误，待核实项对应警告。未定义的严重程度会引发参数异常。
    internal static DiagnosticDescriptor ToDescriptor(this Rule rule, bool enabledByDefault = true)
    {
        var severity = rule.Severity switch
        {
            Severity.Forbidden => DiagnosticSeverity.Error,
            Severity.Attention => DiagnosticSeverity.Warning,
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule.Severity, "Unknown rule severity.")
        };

        return new DiagnosticDescriptor(rule.Id, rule.Title, rule.Message, "Aix.Hot",
            severity, enabledByDefault, description: rule.Impact);
    }
}
