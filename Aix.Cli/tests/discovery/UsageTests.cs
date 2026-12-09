using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 用法页文本:程序名由调用方给
public class UsageTests
{
    // 把测试 dll 里的夹具全部解析、建树(真实 Type 就够:这里只验文本拼法),取指定类的那个节点——可以是子命令,
    // 所以要整棵树一起建
    private static CommandInfo Node(Type type)
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        var problems = new List<string>();
        Discover.Scan(typeof(Fixtures).Assembly.GetTypes(), commands, problems);
        Assert.Empty(problems);
        return Discover.BuildTree(commands).Values.SelectMany(SelfAndSubs)
            .Single(c => c.Classname == type.FullName);
    }

    private static IEnumerable<CommandInfo> SelfAndSubs(CommandInfo cmd)
    {
        yield return cmd;
        foreach (var sub in cmd.Subs.SelectMany(SelfAndSubs)) yield return sub;
    }

    [Fact]
    public void 整页_程序名用调用方给的()
    {
        // 多动作叶子命令:Usage 行落到 <action>;选项按动作分段,节头带"程序名 路径 动作名"
        var page = Usage.Build(Node(typeof(Fixtures.CmdFull)), "mytool");
        Assert.StartsWith("Usage: mytool start-demo <action> [options]", page);
        Assert.Contains("Options for 'mytool start-demo Kickoff':", page);

        // 换个程序名只是换了一个词
        Assert.StartsWith("Usage: aix start-demo <action> [options]",
            Usage.Build(Node(typeof(Fixtures.CmdFull)), "aix"));
    }

    [Fact]
    public void 整页_单默认动作命令不列动作节()
    {
        // 整条命令就是单个默认动作:动作词永远不用敲,Usage 行不占位、不列 Actions;
        // 命令没写 Desc 拿动作的 Desc 顶上;列宽 = 最宽选项名 + 两格,必填/可重复的尾注都在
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

    [Fact]
    public void 整页_Usage行按节点形状落下个词()
    {
        // 多动作叶子 → <action>;分组节点 → <sub command>(不带动作)或 <sub command or action>(带动作)
        Assert.StartsWith("Usage: a start-demo <action> [options]",
            Usage.Build(Node(typeof(Fixtures.CmdFull)), "a"));
        Assert.StartsWith("Usage: a group-demo <sub command> [options]",
            Usage.Build(Node(typeof(Fixtures.Group)), "a"));
        Assert.StartsWith("Usage: a mixed-demo <sub command or action> [options]",
            Usage.Build(Node(typeof(Fixtures.Mixed)), "a"));

        // 分组节点有子命令一节;纯分组(不带动作)没有 Actions 节
        var group = Usage.Build(Node(typeof(Fixtures.Group)), "a");
        Assert.Contains("Sub Commands:", group);
        Assert.DoesNotContain("Actions:", group);
    }

    [Fact]
    public void 动作页_只说这一条动作()
    {
        var cmd = Node(typeof(Fixtures.CmdFull));
        var page = Usage.Build(cmd, cmd.Actions.Single(a => a.Name == "Kickoff"), "mytool");

        // Usage 行直接落到动作;选项节头不带 "for ..." 前缀
        Assert.StartsWith("Usage: mytool start-demo Kickoff [options]", page);
        Assert.Contains("踢人下线", page);
        Assert.Contains("Options:", page);
        Assert.DoesNotContain("Options for", page);
        Assert.Contains("--userid", page);
        Assert.Contains("(int, required)", page);
    }

    [Fact]
    public void 整页_单个非默认动作的命令_Usage行落动作_选项节头不带动作名()
    {
        // 只有一个动作又不是默认:动作词要敲,Usage 行落 <action>;动作节照列;
        // 选项只有一份、没有可消歧的对象,节头不带动作名(与 sole 同一规则);没写 Desc 的选项右列从" (类型"起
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
        // 命令与动作都没写 Desc:Usage 行之后直接结束,不留空行
        Assert.Equal("Usage: mytool bare [options]", Usage.Build(Node(typeof(Fixtures.CmdBare)), "mytool"));
    }

    [Fact]
    public void 整页_选项默认值为null标optional_没有描述的选项右列以空格开头()
    {
        // 列宽 = 最宽的 --features(10 列) + 两格；描述为空时右列还有一个前导空格。
        var page = Usage.Build(Node(typeof(Fixtures.CmdShape)), "mytool");
        Assert.Contains("  --colors     (Red|Blue[], optional, repeatable)", page);
        Assert.Contains("  --features   (None|Fast|Safe, default: 3)", page);
        Assert.Contains("  --flag      开关 (bool, default: true)", page);
        Assert.Contains("  --ratio     比例 (float, default: 0.5)", page);

        // 默认值为 null 的标量标 optional，不写 default。
        var nulls = Usage.Build(Node(typeof(Fixtures.Nulls)), "mytool");
        Assert.Contains("  --note  备注 (string, optional)", nulls);
    }
}
