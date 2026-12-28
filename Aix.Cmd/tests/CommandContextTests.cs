using Xunit;

namespace Aix.Cmd.Tests;

// 验证每次调用独立保存原始参数和输出。
public class CommandContextTests
{
    [Fact]
    public void Args_保留原始顺序和值_不随调用方修改()
    {
        string[] input = ["server", "--flag", "two words", "--flag=true", "", "two words"];
        var ctx = new CommandContext(input);
        input[0] = "changed";

        Assert.Equal(["server", "--flag", "two words", "--flag=true", "", "two words"], ctx.Args);
        if (ctx.Args is IList<string> list)
            Assert.Throws<NotSupportedException>(() => list[0] = "changed");
        if (ctx.Args is System.Collections.ICollection collection)
        {
            // 有的只读包装会经 SyncRoot 暴露底层数组。不支持同步根也是合法的。
            object? root = null;
            var error = Record.Exception(() => { root = collection.SyncRoot; });
            if (error is not null) Assert.IsType<NotSupportedException>(error);
            Assert.False(root is string[]);
        }
    }

    [Fact]
    public void 空输入_参数是空集合()
    {
        var ctx = new CommandContext([]);

        Assert.Empty(ctx.Args);
    }

    [Fact]
    public void 各次调用的输出互不影响()
    {
        using var one = new StringWriter();
        using var two = new StringWriter();
        var first = new CommandContext([]) { Output = one, Error = two };
        var second = new CommandContext([]) { Output = two, Error = one };
        first.WriteLine("first");
        second.WriteLine("second");
        first.WriteError("a");
        second.WriteError("b");
        Assert.Equal($"first{Environment.NewLine}b{Environment.NewLine}", one.ToString());
        Assert.Equal($"second{Environment.NewLine}a{Environment.NewLine}", two.ToString());
    }
}
