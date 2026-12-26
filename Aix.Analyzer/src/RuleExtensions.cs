using Aix.Hot;
using Microsoft.CodeAnalysis;

// 统一把热更规则转换为 Roslyn 诊断，具体分析器只需选择规则。

namespace Aix.Analyzer;

internal static class RuleExtensions
{
    // 生成规则的诊断描述，默认启用。禁止项对应错误，待核实项对应警告。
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
