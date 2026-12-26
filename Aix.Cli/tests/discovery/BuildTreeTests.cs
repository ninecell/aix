using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 建树:报错情形为主,外带 Extensible 放行的两条;拿手搓的节点直接喂 BuildTree(这些形状用夹具造不出来——真造出来整个测试 dll 的扫描都得废)
public class BuildTreeTests
{
    // 手搓一个节点:名字/类名/父类名 + 动作表。所在程序集不写:建树只在"别的程序集往它下面挂子命令"时才看它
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

        var first = CommandDiscover.BuildTree(nodes)["GROUP"];
        var second = CommandDiscover.BuildTree(nodes)["group"];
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
        // 两个类都报出来、按类名排好:只报一个看不出跟谁撞了;顺序是程序定死的,全文逐字断言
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
        // 环里的类名排好再报,全文逐字断言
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
        // 两个类都报出来、按类名排好:挂在同一个开放扩展的父命令下的子命令常来自不同程序集,只报一个看不出是哪两份
        Assert.Equal("duplicate sub command 'x' under 'demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 建树_根命令仅大小写不同报重名()
    {
        // 名字匹配全库忽略大小写,仅大小写不同的两条根命令没有共存余地。
        // 大写拼写的那条故意先给:报错里写哪个拼写、两个类名谁先谁后,都不跟着收集表的枚举顺序走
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
        // 大写拼写的那条故意先给(理由同根命令那条)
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
        var root = CommandDiscover.BuildTree(nodes)["demo"];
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
        var cmd = CommandDiscover.BuildTree(nodes)["root"];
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
        var leaf = CommandDiscover.BuildTree(nodes)["leaf"];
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

    // ParentAsm 程序集里的 parent 节点(按 extensible 开放或关闭扩展) + 挂在它下面、来自 childAsm 程序集的 child 节点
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
        // 父命令写了 Extensible = false(如 help/version):别的程序集用 Parent 挂到它下面,扫描期就报,不悄悄丢掉
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(Attach(false, "ChildAsm")));
        Assert.Contains("cannot be attached under 'parent'", e.Message);
    }

    [Fact]
    public void 建树_别的程序集往开放扩展的命令下挂子命令照常()
    {
        var roots = CommandDiscover.BuildTree(Attach(true, "ChildAsm"));
        Assert.Equal(["child"], roots["parent"].Children.Select(s => s.Name));
    }

    [Fact]
    public void 建树_同一程序集往关了扩展的命令下挂子命令照常()
    {
        // Extensible 只管别的程序集:同一个程序集里的嵌套/Parent 不受限
        var roots = CommandDiscover.BuildTree(Attach(false, "ParentAsm"));
        Assert.Equal(["child"], roots["parent"].Children.Select(s => s.Name));
    }
}
