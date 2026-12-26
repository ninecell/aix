using Aix.Hot;
using Microsoft.CodeAnalysis;
using Xunit;

// 验证规则转换后的默认设置，不受 Task.Run 实验开关影响。

namespace Aix.Analyzer.Tests;

public class RuleExtensionsTests
{
    // 诊断应沿用规则编号和影响说明，禁止项报错，待核实项警告。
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

    // 遇到未定义的严重程度应指出规则参数无效，避免错误分级。
    [Fact]
    public void 未知严重程度不能默认为警告()
    {
        var rule = new Rule("AIX_HOT_SAMPLE", "Sample", "Message", "Impact", (Severity)(-1), Stage.Compile);
        Assert.Throws<ArgumentOutOfRangeException>("rule", () => rule.ToDescriptor());
    }
}
