using Xunit;

namespace Aix.Cmd.Tests;

// 验证修改原始集合或尝试替换只读列表元素都不会改变命令树。
public class CommandInfoTests
{
    [Fact]
    public void 命令和动作保存集合快照_从外面也改不动()
    {
        var arg = new ArgInfo("id", "", "int", true, "");
        var args = new List<ArgInfo> { arg };
        var run = new ActionInfo("Run", "", args) { Default = true };
        var actions = new List<ActionInfo> { run };
        var leaf = new CommandInfo("leaf", "App.Leaf", "", actions);
        var subs = new List<CommandInfo> { leaf };
        var root = new CommandInfo("app", "App", "", actions) { Children = new CommandTree(subs) };

        args.Clear();
        actions.Clear();
        subs.Clear();
        Assert.Same(arg, Assert.Single(run.Args));
        Assert.Same(run, Assert.Single(leaf.Actions));
        Assert.Same(leaf, Assert.Single(root.Children));
        Assert.True(leaf.IsSole);
        Assert.False(root.IsSole);

        AssertCannotReplace(run.Args);
        AssertCannotReplace(leaf.Actions);
        AssertCannotReplace(root.Children);
    }

    private static void AssertCannotReplace<T>(IReadOnlyList<T> values)
    {
        if (values is IList<T> list)
            Assert.Throws<NotSupportedException>(() => list[0] = values[0]);
    }
}
