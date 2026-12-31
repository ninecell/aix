using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证不同命令和动作的用法页准确显示调用路径、选项和说明。
public class UsageTests
{
    // 根据声明类型查找测试命令在命令树中的节点。
    // 说明：目标也可能是子命令，必须先构建完整的树才能得到正确的路径。
    private static CommandInfo Node(Type type)
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        var problems = new List<string>();
        var matches = CommandDiscoverTests.RuntimeCommands(typeof(Fixtures).Assembly);
        CommandDiscover.Collect(matches, commands, problems, CommandTypes.Runtime);
        Assert.Empty(problems);
        return CommandDiscover.BuildTree(commands).SelectMany(SelfAndSubs)
            .Single(c => c.Classname == type.FullName);
    }

    // 依次枚举当前命令及其全部后代命令。
    private static IEnumerable<CommandInfo> SelfAndSubs(CommandInfo cmd)
    {
        yield return cmd;
        foreach (var sub in cmd.Children.SelectMany(SelfAndSubs)) yield return sub;
    }

    [Fact]
    public void 整页_程序名用调用方给的()
    {
        var cmd = Node(typeof(Fixtures.CmdFull));
        var page = Usage.Build(cmd, "mytool");
        Assert.StartsWith("Usage: mytool start-demo [options]" + Environment.NewLine +
                          "Usage: mytool start-demo <action> [options]", page);
        Assert.Contains("Options for 'mytool start-demo':", page);
        Assert.Contains("Options for 'mytool start-demo Kickoff':", page);
        Assert.DoesNotContain("Run", page);

        // 替换程序名时，默认动作和具名动作的选项标题也应使用新名称。
        Assert.Equal(page.Replace("mytool", "aix"), Usage.Build(cmd, "aix"));
    }

    [Fact]
    public void 整页_单默认动作命令不列动作节()
    {
        // 命令未写说明时，唯一默认动作的说明应作为摘要，选项仍需区分必填和可重复。
        Assert.Equal(
            [
                "Usage: mytool words-demo [options]",
                "回声",
                "",
                "Options:",
                "  --name   名字 (string, required)",
                "  --words  剩余词 (string[], optional, repeatable)"
            ],
            Usage.Build(Node(typeof(Fixtures.CmdWords)), "mytool").Split(Environment.NewLine));
    }

    [Theory]
    [InlineData(false, "[options]")]
    [InlineData(true, "[arguments...]")]
    public void 整页_单默认动作保留不同描述_相同描述只显示一次(bool raw, string tail)
    {
        var action = new ActionInfo("Run", "Action details", []) { Default = true, Raw = raw };
        var cmd = new CommandInfo("tool", "Tool", "Command summary", [action]);
        var usage = $"Usage: a tool {tail}";
        Assert.Equal([usage, "Command summary", "Action details"], Usage.Build(cmd, "a").Split(Environment.NewLine));

        var same = new CommandInfo("tool", "Tool", action.Desc, [action]);
        Assert.Equal([usage, "Action details"], Usage.Build(same, "a").Split(Environment.NewLine));
    }

    [Fact]
    public void 整页_Usage行按节点形状落下个词()
    {
        // 没有默认动作的叶子命令必须指定动作名，纯分组则必须指定子命令。
        Assert.StartsWith("Usage: a no-default <action> [options]",
            Usage.Build(Node(typeof(Fixtures.CmdNoDefault)), "a"));
        Assert.StartsWith("Usage: a group-demo <sub command> ...",
            Usage.Build(Node(typeof(Fixtures.Group)), "a"));
        // 默认动作不需要方法名，因此此处只有子命令需要额外的路径段。
        Assert.Equal(
            [
                "Usage: a mixed-demo [options]",
                "Usage: a mixed-demo <sub command> ...",
                "混合",
                "Default: 容器自己的动作",
                "",
                "Sub Commands:",
                "  inner  内层"
            ],
            Usage.Build(Node(typeof(Fixtures.Mixed)), "a").Split(Environment.NewLine));

        var group = Usage.Build(Node(typeof(Fixtures.Group)), "a");
        Assert.Contains("Sub Commands:", group);
        Assert.DoesNotContain("Actions:", group);
    }

    [Fact]
    public void 整页_有子命令和具名动作时默认方法名不参与列表和列宽()
    {
        var def = new ActionInfo("VeryLongInternalMethod", "check status", []) { Default = true };
        var cmd = new CommandInfo("tool", "Tool", "", [def, new ActionInfo("Stop", "stop tool", [])])
        {
            Children = new CommandTree([new CommandInfo("child", "Child", "child tool", [def])])
        };
        Assert.Equal(
            [
                "Usage: a tool [options]",
                "Usage: a tool <sub command> ...",
                "Usage: a tool <action> [options]",
                "Default: check status",
                "",
                "Sub Commands:",
                "  child  child tool",
                "",
                "Actions:",
                "  Stop   stop tool"
            ],
            Usage.Build(cmd, "a").Split(Environment.NewLine));
    }

    [Fact]
    public void Raw动作页显示尾参而非选项_整命令页保留动作自己的用法说明()
    {
        var raw = new ActionInfo("Forward", "Pass each argument through unchanged.", []) { Default = true, Raw = true };
        var cmd = new CommandInfo("tool", "Tool", "Run tool", [raw]);
        Assert.Equal(
            ["Usage: a tool [arguments...]", "Run tool", raw.Desc],
            Usage.Build(cmd, "a").Split(Environment.NewLine));

        var mixed = new CommandInfo("tool", "Tool", "", [raw, new ActionInfo("Other", "", [])]);
        Assert.Equal($"Usage: a tool [arguments...]{Environment.NewLine}{raw.Desc}",
            Usage.Build(mixed, raw, "a"));
        Assert.Equal("Usage: a tool Other [options]", Usage.Build(mixed, mixed.Actions[1], "a"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void 混合动作整页分别列出尾参语法_默认动作永远不占路径词(bool typedDefault, bool hasChild)
    {
        var raw = new ActionInfo("Forward", "", []) { Raw = true, Default = !typedDefault };
        var typed = new ActionInfo("Run", "", []) { Default = typedDefault };
        var cmd = new CommandInfo("tool", "Tool", "", [raw, typed])
            { Path = "parent tool", Children = hasChild ? new CommandTree([new CommandInfo("child", "Child", "", [typed])]) : CommandTree.Empty };

        var expected = new List<string>
        {
            typedDefault ? "Usage: a parent tool [options]" : "Usage: a parent tool [arguments...]"
        };
        if (hasChild) expected.Add("Usage: a parent tool <sub command> ...");
        expected.Add(typedDefault ? "Usage: a parent tool Forward [arguments...]" : "Usage: a parent tool <action> [options]");
        if (hasChild) expected.AddRange(["", "Sub Commands:", "  child"]);
        expected.AddRange(["", "Actions:", typedDefault ? "  Forward" : "  Run"]);
        Assert.Equal(expected, Usage.Build(cmd, "a").Split(Environment.NewLine));
    }

    [Fact]
    public void 动作页_只说这一条动作()
    {
        var cmd = Node(typeof(Fixtures.CmdFull));
        var page = Usage.Build(cmd, cmd.Actions.Single(a => a.Name == "Kickoff"), "mytool");

        // 单个动作的用法页无需在选项标题中重复动作路径。
        Assert.StartsWith("Usage: mytool start-demo Kickoff [options]", page);
        Assert.Contains("踢人下线", page);
        Assert.Contains("Options:", page);
        Assert.DoesNotContain("Options for", page);
        Assert.Contains("--userid", page);
        Assert.Contains("(int, required)", page);

        var defaultPage = Usage.Build(cmd, cmd.Actions.Single(a => a.Default), "mytool");
        Assert.StartsWith("Usage: mytool start-demo [options]" + Environment.NewLine, defaultPage);
        Assert.Contains("--node", defaultPage);
        Assert.DoesNotContain("Run", defaultPage);
        Assert.DoesNotContain("--userid", defaultPage);
    }

    [Fact]
    public void 整页_单个非默认动作的命令_Usage行落动作_选项节头不带动作名()
    {
        // 唯一的非默认动作仍须指定动作名，但只有一组选项，标题中无需再写动作名。
        Assert.Equal(
            [
                "Usage: mytool solo-demo <action> [options]",
                "单动作",
                "",
                "Actions:",
                "  Run  唯一动作",
                "",
                "Options:",
                "  --x   (int, required)"
            ],
            Usage.Build(Node(typeof(Fixtures.CmdSolo)), "mytool").Split(Environment.NewLine));
    }

    [Fact]
    public void 整页_没有描述就不出描述行()
    {
        Assert.Equal("Usage: mytool bare [options]", Usage.Build(Node(typeof(Fixtures.CmdBare)), "mytool"));
    }

    [Fact]
    public void 整页_选项默认值为null标optional_没有描述的选项右列以空格开头()
    {
        // 最长选项名 --features 占十列，列间再留两格。说明为空时，类型前仍有一个空格。
        var page = Usage.Build(Node(typeof(Fixtures.CmdShape)), "mytool");
        Assert.Contains("  --colors     (Red|Blue[], optional, repeatable)", page);
        Assert.Contains("  --features   (None|Fast|Safe, default: 3)", page);
        Assert.Contains("  --flag      开关 (bool, default: true)", page);
        Assert.Contains("  --ratio     比例 (float, default: 0.5)", page);

        // 默认值为 null 的标量应标为可选，不显示默认值。
        var nulls = Usage.Build(Node(typeof(Fixtures.Nulls)), "mytool");
        Assert.Contains("  --note  备注 (string, optional)", nulls);
    }
}
