using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证不同程序集的根命令不能重名，并检查命令的文本表示和相等性。
public class RootCommandTests
{
    // 用命令名、类全名和程序集简单名称创建可用于比较的命令。
    private static CommandInfo Node(string name, string className, string asmName)
    {
        return new CommandInfo(name, className, "", [new ActionInfo("Run", "", [])]) { AsmName = asmName };
    }

    [Fact]
    public void 建树时拒绝不同程序集中的同名根命令()
    {
        var declarations = new Dictionary<string, CommandDeclaration>
        {
            ["Ns.A"] = new("demo", "Ns.A", "", []) { AsmName = "asm" },
            ["Ns.B"] = new("Demo", "Ns.B", "", []) { AsmName = "other" }
        };
        var e = Assert.Throws<Exception>(() => CommandDiscover.BuildTree(declarations));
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
