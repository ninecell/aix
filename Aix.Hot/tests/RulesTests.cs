using System.Reflection;
using Xunit;

// 验证热更规则的定义、编号和分级，确保新增规则也符合约定。

namespace Aix.Hot.Tests;

public class RulesTests
{
    // 收集所有静态规则字段，避免另建一份容易漏项的清单。
    private static readonly FieldInfo[] Fields = typeof(Rules)
        .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(field => field.FieldType == typeof(Rule))
        .ToArray();

    // 各字段保存的规则值，用于核对诊断内容和检查阶段。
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
    // 处理建议和热更影响要分别说明，不能只重复同一句话。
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

    // 核对代表性规则的完整阶段组合，防止遗漏或多指定检查阶段。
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

    // 核对需要提醒和必须禁止的情形是否分别定级。
    // 说明：引用 Task.Run 只需提醒；任务可能跨版继续运行且无人等待或接管时才禁止切换。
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
