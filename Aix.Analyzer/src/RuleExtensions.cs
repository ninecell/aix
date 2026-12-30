using Aix.Hot;
using Microsoft.CodeAnalysis;

// 将热更规则转换为 Roslyn 诊断描述。

namespace Aix.Analyzer;

internal static class RuleExtensions
{
    // 为热更规则生成同编号的 Roslyn 诊断描述，将处理建议和热更影响分别作为消息和详细说明。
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
