using Aix.Hot;
using Microsoft.CodeAnalysis;

// 统一把热更规则转换为 Roslyn 诊断，具体分析器只需选择规则。

namespace Aix.Analyzer;

internal static class RuleExtensions
{
    internal static DiagnosticDescriptor ToDescriptor(this Rule rule)
    {
        return new DiagnosticDescriptor(rule.Id, rule.Title, rule.Message, rule.Category,
            DiagnosticSeverity.Warning, rule.EnabledByDefault);
    }
}
