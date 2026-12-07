using Xunit;

namespace Aix.Cmd.Tests;

public class ContextTests
{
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
