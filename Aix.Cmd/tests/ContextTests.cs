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
        Assert.Equal(["a", "b"], ctx.GetOption("node"));
        Assert.Equal(["a", "b"], ctx.GetOption("NODE"));
        Assert.Equal(["true"], ctx.GetOption("debug"));
        Assert.Null(ctx.GetOption("missing"));
        Assert.Empty(ctx.Commands);
    }

    [Fact]
    public void 选项名和值的只读视图_能看到后来追加的内容()
    {
        var ctx = new Context(["--Node=a", "--flag"]);
        var names = ctx.OptionNames;
        var values = Assert.IsAssignableFrom<IReadOnlyList<string>>(ctx.GetOption("node"));
        ctx.AddOption("NODE", "b");
        ctx.AddOption("extra", "c");

        if (names is ICollection<string> keys)
            Assert.Throws<NotSupportedException>(() => keys.Clear());
        if (values is IList<string> list)
            Assert.Throws<NotSupportedException>(() => list[0] = "changed");
        if (names is System.Collections.ICollection nameCollection)
            Assert.False(nameCollection.SyncRoot is System.Collections.IDictionary);
        if (values is System.Collections.ICollection valueCollection)
            Assert.False(valueCollection.SyncRoot is List<string> or string[]);

        Assert.Equal(["Node", "flag", "extra"], names);
        Assert.Equal(["a", "b"], values);
        Assert.Equal(["a", "b"], ctx.GetOption("NODE"));
    }

    [Fact]
    public void 根命令表_按名称忽略大小写查找_不随传入列表变化()
    {
        var root = new CommandInfo("Server", "ServerCommand", "", []);
        var roots = new List<CommandInfo> { root };
        var ctx = new Context([], roots);
        roots.Clear();

        Assert.Single(ctx.Commands);
        Assert.Same(root, ctx.Commands["server"]);
        if (ctx.Commands is IDictionary<string, CommandInfo> dictionary)
            Assert.Throws<NotSupportedException>(() => dictionary.Remove("Server"));
        Assert.Same(root, ctx.Commands["SERVER"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ParseCount_只影响解析的前缀_不裁剪原始参数(int count)
    {
        string[] input = ["build", "--flag"];
        var ctx = new Context(input, [], count);

        Assert.Equal(input, ctx.Args);
        Assert.Equal(count >= 1 ? "build" : null, ctx.PopWord());
        Assert.Equal(count == 2, ctx.GetOption("flag") is not null);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void ParseCount_不能超出参数范围(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>("parseCount", () => new Context(["build"], [], count));
    }
}
