using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证命令树的父子关系、名称冲突、动作组合和跨程序集扩展规则。
// 说明：直接构造命令声明，避免无效样例阻止整个测试程序集的正常扫描。
public class BuildTreeTests
{
    // 按名称、类型、父命令和动作创建测试用命令声明。
    private static CommandDeclaration Node(string name, string typeName, string? parent = null,
        params ActionInfo[] actions)
    {
        return new CommandDeclaration(name, typeName, "", [.. actions]) { ParentType = parent };
    }

    [Fact]
    public void 建树_同一批声明重复建树_输出有序且彼此独立()
    {
        var actions = new List<ActionInfo> { new("A", "", []), new("Z", "", []) };
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.B"] = Node("beta", "Ns.B", "Ns.Root", new ActionInfo("Run", "", [])),
            ["Ns.Root"] = new("group", "Ns.Root", "", actions),
            ["Ns.A"] = Node("alpha", "Ns.A", "Ns.Root", new ActionInfo("Run", "", []))
        };

        var first = Assert.IsType<CommandInfo>(CommandDiscover.BuildTree(nodes).Get("GROUP"));
        var second = Assert.IsType<CommandInfo>(CommandDiscover.BuildTree(nodes).Get("group"));
        Assert.NotSame(first, second);
        Assert.Equal(["A", "Z"], actions.Select(a => a.Name));
        actions.Clear();
        foreach (var root in new[] { first, second })
        {
            Assert.Equal("group", root.Path);
            Assert.Equal(["A", "Z"], root.Actions.Select(a => a.Name));
            Assert.Equal(["group alpha", "group beta"], root.Children.Select(s => s.Path));
        }
    }

    [Fact]
    public void 建树_根命令同名不同类报错()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.A"] = Node("demo", "Ns.A", null, new ActionInfo("Run", "", [])),
            ["Ns.B"] = Node("demo", "Ns.B", null, new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        // 错误中应按类名顺序列出冲突双方，便于定位两个声明。
        Assert.Equal("duplicate command 'demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 建树_父类型不在扫描结果里报孤儿()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.A"] = Node("demo", "Ns.A", "Ns.Missing")
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Contains("'Ns.Missing' is not a scanned command", e.Message);
    }

    [Fact]
    public void 建树_父链成环报错()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.A"] = Node("a", "Ns.A", "Ns.B", new ActionInfo("Run", "", [])),
            ["Ns.B"] = Node("b", "Ns.B", "Ns.A", new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("command parent cycle involving: Ns.A, Ns.B", e.Message);
    }

    [Fact]
    public void 建树_兄弟子命令重名报错()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group"),
            ["Ns.A"] = Node("x", "Ns.A", "Ns.Group"),
            ["Ns.B"] = Node("x", "Ns.B", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        // 同级命令可能来自不同程序集，错误信息应同时指出两个声明类。
        Assert.Equal("duplicate sub command 'x' under 'demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 建树_根命令仅大小写不同报重名()
    {
        // 特意先提供大写拼写，检查错误中的名称拼写和类名顺序不依赖收集顺序。
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.B"] = Node("Demo", "Ns.B", null, new ActionInfo("Run", "", [])),
            ["Ns.A"] = Node("demo", "Ns.A", null, new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("duplicate command 'Demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 建树_兄弟子命令仅大小写不同报重名()
    {
        // 同级子命令也应按固定顺序报告大小写冲突。
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group"),
            ["Ns.B"] = Node("CASE-A", "Ns.B", "Ns.Group"),
            ["Ns.A"] = Node("case-a", "Ns.A", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("duplicate sub command 'CASE-A' under 'demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 建树_子命令名撞父命令动作名报错()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group", null, new ActionInfo("Sys", "", [])),
            ["Ns.Sys"] = Node("sys", "Ns.Sys", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("sub command 'sys' conflicts with action 'Sys' of command 'demo'", e.Message);
    }

    [Fact]
    public void 建树_子命令可与默认方法同名_也可与显式Raw动作并存()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group", null, new ActionInfo("Run", "", []) { Default = true },
                new ActionInfo("Forward", "", []) { Raw = true }),
            ["Ns.Run"] = Node("run", "Ns.Run", "Ns.Group", new ActionInfo("Go", "", []))
        };
        var root = Assert.IsType<CommandInfo>(CommandDiscover.BuildTree(nodes).Get("demo"));
        Assert.Equal("Run", root.Actions.Single(a => a.Default).Name);
        Assert.Equal("Forward", root.Actions.Single(a => a.Raw).Name);
        Assert.Equal("demo run", Assert.Single(root.Children).Path);
    }

    [Fact]
    public void 建树_转交子命令必须有Raw默认动作()
    {
        var root = Node("root", "Root", null, new ActionInfo("List", "", [])) with { ForwardChildren = true };
        var nodes = new Dictionary<string, CommandDeclaration> { ["Root"] = root };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("command 'root' (Root) with ForwardChildren must have a default raw action", e.Message);

        nodes["Root"] = root with { Actions = [.. root.Actions, new ActionInfo("Run", "", []) { Default = true, Raw = true }] };
        nodes["Leaf"] = Node("leaf", "Leaf", "Root", new ActionInfo("Go", "", []));
        var cmd = Assert.IsType<CommandInfo>(CommandDiscover.BuildTree(nodes).Get("root"));
        Assert.True(cmd.ForwardChildren);
        Assert.Equal("leaf", Assert.Single(cmd.Children).Name);
    }

    [Fact]
    public void 建树_Raw默认动作不可有同级动作()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group"),
            ["Ns.Leaf"] = Node("leaf", "Ns.Leaf", "Ns.Group", new ActionInfo("Other", "", []),
                new ActionInfo("Forward", "", []) { Default = true, Raw = true })
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("command 'demo leaf' (Ns.Leaf) with default raw action 'Forward' cannot have other actions or sub commands", e.Message);
    }

    [Theory]
    [InlineData("ParentAsm")]
    [InlineData("ChildAsm")]
    public void 建树_Raw默认动作不可有子命令(string childAsm)
    {
        var nodes = Attach(true, childAsm);
        nodes["Ns.Parent"] = nodes["Ns.Parent"] with
        {
            Actions = [new ActionInfo("Forward", "", []) { Default = true, Raw = true }]
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Equal("command 'parent' (Ns.Parent) with default raw action 'Forward' cannot have other actions or sub commands", e.Message);
    }

    [Fact]
    public void 建树_Raw默认动作可独占叶子()
    {
        var nodes = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Leaf"] = Node("leaf", "Ns.Leaf", null, new ActionInfo("Forward", "", []) { Default = true, Raw = true })
        };
        var leaf = Assert.IsType<CommandInfo>(CommandDiscover.BuildTree(nodes).Get("leaf"));
        Assert.True(leaf.IsSole);
        Assert.True(Assert.Single(leaf.Actions).Raw);
    }

    [Fact]
    public void 建树_既无动作又无子命令的空节点报错()
    {
        var nodes = new Dictionary<string, CommandDeclaration> { ["Ns.A"] = Node("demo", "Ns.A") };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(nodes));
        Assert.Contains("has no [Action] method and no sub command", e.Message);
    }

    // 创建一对父子命令，分别指定父命令是否允许扩展和子命令所在的程序集。
    private static Dictionary<string, CommandDeclaration> Attach(bool extensible, string childAsm)
    {
        return new Dictionary<string, CommandDeclaration>
        {
            ["Ns.Parent"] = new("parent", "Ns.Parent", "", [new ActionInfo("Run", "", [])])
                { AsmName = "ParentAsm", Extensible = extensible },
            ["Ns.Child"] = new("child", "Ns.Child", "", [new ActionInfo("Run", "", [])])
                { ParentType = "Ns.Parent", AsmName = childAsm }
        };
    }

    [Fact]
    public void 建树_别的程序集往关了扩展的命令下挂子命令报错()
    {
        // 禁止扩展时，来自其他程序集的子命令应触发错误，而不是被忽略。
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(Attach(false, "ChildAsm")));
        Assert.Contains("cannot be attached under 'parent'", e.Message);
    }

    [Fact]
    public void 建树_别的程序集往开放扩展的命令下挂子命令照常()
    {
        var roots = CommandDiscover.BuildTree(Attach(true, "ChildAsm"));
        Assert.Equal(["child"], Assert.IsType<CommandInfo>(roots.Get("parent")).Children.Select(s => s.Name));
    }

    [Fact]
    public void 建树_同一程序集往关了扩展的命令下挂子命令照常()
    {
        // Extensible 不限制同一程序集中的嵌套声明或 Parent 指定的父子关系。
        var roots = CommandDiscover.BuildTree(Attach(false, "ParentAsm"));
        Assert.Equal(["child"], Assert.IsType<CommandInfo>(roots.Get("parent")).Children.Select(s => s.Name));
    }
}
