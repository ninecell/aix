using System.Reflection;
using Xunit;

// 从 Rules 自动发现所有定义，避免新增规则时还要维护另一份登记表。

namespace Aix.Hot.Tests;

public class RulesTests
{
    private static readonly FieldInfo[] Fields = typeof(Rules)
        .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(field => field.FieldType == typeof(Rule))
        .ToArray();

    private static readonly Rule[] Definitions = Fields
        .Select(field => Assert.IsType<Rule>(field.GetValue(null)))
        .ToArray();

    [Fact]
    public void 规则只在内部可见且不可重新赋值()
    {
        Assert.All(Fields, field =>
        {
            Assert.True(field.IsAssembly, field.Name);
            Assert.True(field.IsInitOnly, field.Name);
        });
    }

    [Fact]
    public void 规则编号唯一且可直接用作诊断编号()
    {
        Assert.NotEmpty(Definitions);
        Assert.Distinct(Definitions.Select(rule => rule.Id));
        Assert.All(Definitions, rule => Assert.Matches(@"\AAIX_HOT_[A-Z][A-Z0-9]*(_[A-Z0-9]+)*\z", rule.Id));
    }

    [Fact]
    public void 每条规则都说明处理方法和热更影响()
    {
        Assert.All(Definitions, rule =>
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Title), rule.Id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Message), rule.Id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Impact), rule.Id);
            Assert.NotEqual(rule.Message, rule.Impact);
            Assert.True(Enum.IsDefined(rule.Severity), rule.Id);
        });
    }

    [Fact]
    public void 每条规则至少指定一个阶段且只使用已定义的标志位()
    {
        // Enum.IsDefined 不能判断用多个标志组合出的值是否合法。
        var valid = Stage.Compile | Stage.Build | Stage.Startup | Stage.Runtime
                    | Stage.PreReload | Stage.Reload | Stage.PostReload;
        Assert.All(Definitions, rule =>
        {
            Assert.NotEqual(Stage.None, rule.Stages);
            Assert.Equal(Stage.None, rule.Stages & ~valid);
        });
    }

    [Theory]
    [InlineData("AIX_HOT_TASK_RUN", Stage.Compile)]
    [InlineData("AIX_HOT_ARTIFACT_MISMATCH", Stage.Build | Stage.Startup | Stage.PreReload)]
    [InlineData("AIX_HOT_CALLBACK_REGISTRATION", Stage.Compile | Stage.Runtime)]
    [InlineData("AIX_HOT_INCOMPATIBLE_STATE", Stage.Build | Stage.PreReload | Stage.Reload)]
    [InlineData("AIX_HOT_SHARED_STATE_WRITE", Stage.Compile | Stage.Reload)]
    [InlineData("AIX_HOT_PREMATURE_SIDE_EFFECT", Stage.Compile | Stage.PreReload | Stage.Reload)]
    [InlineData("AIX_HOT_PENDING_WORK", Stage.Reload)]
    [InlineData("AIX_HOT_RETIREMENT_PENDING", Stage.PostReload)]
    public void 检查阶段区分单阶段与跨阶段规则(string id, Stage expected)
    {
        var rule = Assert.Single(Definitions, candidate => candidate.Id == id);
        Assert.Equal(expected, rule.Stages);
    }

    [Theory]
    [InlineData("AIX_HOT_TASK_RUN", Severity.Attention)]
    [InlineData("AIX_HOT_UNOWNED_WORK", Severity.Forbidden)]
    [InlineData("AIX_HOT_HIDDEN_REFERENCE", Severity.Attention)]
    [InlineData("AIX_HOT_RETAINED_REFERENCE", Severity.Forbidden)]
    [InlineData("AIX_HOT_STATE_CONVERSION", Severity.Attention)]
    [InlineData("AIX_HOT_INCOMPATIBLE_STATE", Severity.Forbidden)]
    [InlineData("AIX_HOT_SHARED_STATE_WRITE", Severity.Forbidden)]
    [InlineData("AIX_HOT_EXTERNAL_RETENTION", Severity.Attention)]
    [InlineData("AIX_HOT_UNSUPPORTED_COMPONENT", Severity.Forbidden)]
    [InlineData("AIX_HOT_UNSAFE_RESOURCE_HANDOVER", Severity.Forbidden)]
    [InlineData("AIX_HOT_RETIREMENT_PENDING", Severity.Attention)]
    public void 需要核查的线索与已确认的违规分开定级(string id, Severity expected)
    {
        var rule = Assert.Single(Definitions, candidate => candidate.Id == id);
        Assert.Equal(expected, rule.Severity);
    }
}
