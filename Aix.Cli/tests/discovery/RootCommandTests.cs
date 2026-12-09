using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 登记命令表:同一条命令登记两次不算事(留先登记的那份),同名的不同命令才是重名
public class RootCommandTests
{
    // 手搓一条命令:只填身份三样(名字/类名/所在程序集),动作表给一个空壳动作免得它是空节点
    private static CommandInfo Node(string name, string className, string asmName)
    {
        return new CommandInfo(name, className, "", [new ActionInfo("Run", "", [])]) { AsmName = asmName };
    }

    [Fact]
    public void 登记_同一条命令登记两次跳过_留先登记的那份()
    {
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        var first = Node("demo", "Ns.A", "asm");
        Discover.MergeRoots(roots, [first]);

        // 同一批里再给一次、另一批里再给一次,都一样
        Discover.MergeRoots(roots, [Node("demo", "Ns.A", "asm"), Node("demo", "Ns.A", "asm")]);
        Discover.MergeRoots(roots, [Node("demo", "Ns.A", "asm")]);

        Assert.Single(roots);
        Assert.Same(first, roots["demo"]);
    }

    [Fact]
    public void 登记_同名不同命令报错_与建树的重名报错同一句()
    {
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        Discover.MergeRoots(roots, [Node("demo", "Ns.A", "asm")]);

        // 名字仅大小写不同、类和程序集都不同:重名。名字取 ordinal 小的拼写,类名排好
        var e = Assert.Throws<Exception>(() => Discover.MergeRoots(roots, [Node("Demo", "Ns.B", "other")]));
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
}
