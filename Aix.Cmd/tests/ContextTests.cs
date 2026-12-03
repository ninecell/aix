using Aix.Cmd;
using Xunit;

namespace Aix.Cmd.Tests;

// 登记命令表:同一条命令登记两次不算事(留先登记的那份),同名的不同命令才是重名
public class ContextTests
{
    // 手搓一条命令:只填身份三样(名字/类名/所在程序集),动作表给一个空壳动作免得它是空节点
    private static CommandInfo Node(string name, string className, string asmName)
    {
        return new CommandInfo(name, className, "", [new ActionInfo("Run", "", [])]) { AsmName = asmName };
    }

    [Fact]
    public void 登记_同一条命令登记两次跳过_留先登记的那份()
    {
        var ctx = new Context("", []);
        var first = Node("demo", "Ns.A", "asm");
        ctx.AddCommands(first);

        // 同一批里再给一次、另一批里再给一次,都一样
        ctx.AddCommands(Node("demo", "Ns.A", "asm"), Node("demo", "Ns.A", "asm"));
        ctx.AddCommands(Node("demo", "Ns.A", "asm"));

        Assert.Single(ctx.Commands);
        Assert.Same(first, ctx.FindCommand("demo"));
    }

    [Fact]
    public void 登记_同名不同命令报错_与建树的重名报错同一句()
    {
        var ctx = new Context("", []);
        ctx.AddCommands(Node("demo", "Ns.A", "asm"));

        // 名字仅大小写不同、类和程序集都不同:重名。名字取 ordinal 小的拼写,类名排好
        var e = Assert.Throws<Exception>(() => ctx.AddCommands(Node("Demo", "Ns.B", "other")));
        Assert.Equal("duplicate command 'Demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 身份_ToString给人看_Equals只认命令()
    {
        var a = Node("demo", "Ns.A", "asm");
        // ToString = 名字/类名/描述三样;比较只认 CommandInfo:同一个、值相同的认,别的对象(含 null)一律不等
        Assert.Equal("{Name:demo, Type:Ns.A, Desc:}", a.ToString());
        Assert.True(a.Equals(a));
        Assert.True(a.Equals(Node("demo", "Ns.A", "asm")));
        Assert.False(a.Equals(null));
        Assert.False(a.Equals(new object()));
    }

    [Fact]
    public void 切词_选项与裸词分开收_选项键不分大小写()
    {
        // --key=value / 裸 --key(当 true)进选项表,同键重复追加;其余全是裸词,相对顺序保留
        var ctx = new Context("dir", ["start", "--node=a", "sub", "--debug", "--node=b"]);
        Assert.Equal("dir", ctx.Basedir);

        // 看头不吃,吃头才出;吃完给 null
        Assert.Equal("start", ctx.PeekWord());
        Assert.Equal("start", ctx.PopWord());
        Assert.Equal("sub", ctx.PopWord());
        Assert.Null(ctx.PeekWord());
        Assert.Null(ctx.PopWord());

        // 选项表按参数名绑定,键不分大小写:先按原样建键,查的时候 --NODE 也对上
        Assert.Equal(["a", "b"], ctx.Options["node"]);
        Assert.Equal(["a", "b"], ctx.Options["NODE"]);
        Assert.Equal(["true"], ctx.Options["debug"]);
    }
}
