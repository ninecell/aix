using Xunit;

namespace Aix.Cmd.Tests;

public class ContextTests
{
    [Fact]
    public void Args_保留原始顺序和值_不随解析或调用方修改()
    {
        string[] input = ["server", "--flag", "two words", "--flag=true", "", "two words"];
        var ctx = new Context(input);
        input[0] = "changed";
        Assert.Equal("server", ctx.PopWord());
        ctx.AddOption("extra", "value");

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
    public void 切词_选项与裸词分开收_选项键不分大小写()
    {
        // --key=value / 裸 --key(当 true)进选项表,同键重复追加;其余全是裸词,相对顺序保留
        var ctx = new Context(["start", "--node=a", "sub", "--debug", "--node=b"]);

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
