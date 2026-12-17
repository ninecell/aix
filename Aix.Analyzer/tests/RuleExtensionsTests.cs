using Aix.Hot;
using Microsoft.CodeAnalysis;
using Xunit;

// 单独检查通用转换，避免把 Task.Run 的实验开关当成所有规则的默认行为。

namespace Aix.Analyzer.Tests;

public class RuleExtensionsTests
{
    [Theory]
    [InlineData(Severity.Forbidden, DiagnosticSeverity.Error)]
    [InlineData(Severity.Attention, DiagnosticSeverity.Warning)]
    public void 规则默认启用_按严重程度报告(Severity severity, DiagnosticSeverity expected)
    {
        var rule = new Rule("AIX_HOT_SAMPLE", "Sample", "Message", "Impact", severity, Stage.Compile);
        var descriptor = rule.ToDescriptor();

        Assert.Equal(rule.Id, descriptor.Id);
        Assert.Equal(rule.Impact, descriptor.Description.ToString());
        Assert.Equal(expected, descriptor.DefaultSeverity);
        Assert.True(descriptor.IsEnabledByDefault);
    }

    [Fact]
    public void 未知严重程度不能默认为警告()
    {
        var rule = new Rule("AIX_HOT_SAMPLE", "Sample", "Message", "Impact", (Severity)(-1), Stage.Compile);
        Assert.Throws<ArgumentOutOfRangeException>("rule", () => rule.ToDescriptor());
    }
}
