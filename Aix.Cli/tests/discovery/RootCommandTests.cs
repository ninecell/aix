using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 验证合并根命令时保留首次登记的相同命令，并拒绝同名的不同命令。
public class RootCommandTests
{
    // 用命令名、类全名和程序集简单名称创建可用于比较的命令。
    private static CommandInfo Node(string name, string className, string asmName)
    {
        return new CommandInfo(name, className, "", [new ActionInfo("Run", "", [])]) { AsmName = asmName };
    }

    [Fact]
    public void 登记_同一条命令登记两次跳过_留先登记的那份()
    {
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        var first = Node("demo", "Ns.A", "asm");
        CommandDiscover.Merge(roots, new() { [first.Name] = first });

        CommandDiscover.Merge(roots, new() { ["demo"] = Node("demo", "Ns.A", "asm") });

        Assert.Single(roots);
        Assert.Same(first, roots["demo"]);
    }

    [Fact]
    public void 登记_同名不同命令报错_与建树的重名报错同一句()
    {
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        CommandDiscover.Merge(roots, new() { ["demo"] = Node("demo", "Ns.A", "asm") });

        // 名称仅大小写不同时也算重名，错误中的拼写和类名顺序应固定。
        var e = Assert.Throws<Exception>(() => CommandDiscover.Merge(roots, new() { ["Demo"] = Node("Demo", "Ns.B", "other") }));
        Assert.Equal("duplicate command 'Demo' found in Ns.A and Ns.B", e.Message);
    }

    [Fact]
    public void 身份_ToString给人看_Equals只认命令()
    {
        var a = Node("demo", "Ns.A", "asm");
        // 字符串表示包含说明，但相等性只比较命令名、类全名和程序集简单名称。
        Assert.Equal("{Name:demo, Type:Ns.A, Desc:}", a.ToString());
        Assert.True(a.Equals(a));
        Assert.True(a.Equals(Node("demo", "Ns.A", "asm")));
        Assert.False(a.Equals(null));
        Assert.False(a.Equals(new object()));
    }
}
