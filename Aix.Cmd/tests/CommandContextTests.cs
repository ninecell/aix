using System.Collections.Immutable;
using Xunit;

namespace Aix.Cmd.Tests;

// 验证参数和根命令不受外部修改影响，且启动信息只能成功取出一次。
public class CommandContextTests
{
    [Fact]
    public void Args_保留原始顺序和值_不随调用方修改()
    {
        string[] input = ["server", "--flag", "two words", "--flag=true", "", "two words"];
        var ctx = new CommandContext(input);
        input[0] = "changed";

        Assert.Equal(["server", "--flag", "two words", "--flag=true", "", "two words"], ctx.Args);
        Assert.Empty(ctx.Commands);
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
    public void 空输入_参数和根命令表都是空集合()
    {
        var ctx = new CommandContext([]);

        Assert.Empty(ctx.Args);
        Assert.Empty(ctx.Commands);
    }

    [Fact]
    public void 根命令表_按名称忽略大小写查找_不随传入字典变化()
    {
        var root = new CommandInfo("Server", "ServerCommand", "", []);
        var roots = new Dictionary<string, CommandInfo> { [root.Name] = root };
        string[] input = ["SERVER", "--Node=a", "sub", "--NODE=b", "--"];
        var ctx = new CommandContext(input, roots);
        roots.Clear();
        input[1] = "changed";

        Assert.Equal(["SERVER", "--Node=a", "sub", "--NODE=b", "--"], ctx.Args);
        Assert.Single(ctx.Commands);
        Assert.Same(root, ctx.Commands[ctx.Args[0]]);
        if (ctx.Commands is IDictionary<string, CommandInfo> dictionary)
            Assert.Throws<NotSupportedException>(() => dictionary.Remove("Server"));
        Assert.Same(root, ctx.Commands["server"]);
    }

    [Fact]
    public void 命令清单_保留扫描时的根命令_不随原字典变化()
    {
        var root = new CommandInfo("Server", "ServerCommand", "", []);
        var roots = new Dictionary<string, CommandInfo> { [root.Name] = root };
        var catalog = new CommandCatalog(Guid.NewGuid(), roots);
        roots.Clear();

        Assert.Same(root, catalog.Roots["server"]);
        Assert.Single(catalog.Roots);
    }

    [Fact]
    public void 启动信息_只交给本次调用一次()
    {
        var assemblies = new object();
        var catalog = new CommandCatalog(Guid.NewGuid(), ImmutableDictionary<string, CommandInfo>.Empty);
        var ctx = new CommandContext([], assemblies, catalog);

        Assert.Throws<InvalidOperationException>(() => ctx.TakeStartup<string>());
        var startup = ctx.TakeStartup<object>();
        Assert.Same(assemblies, startup.Assemblies);
        Assert.Same(catalog, startup.Commands);
        Assert.Same(catalog.Roots, ctx.Commands);
        Assert.Throws<InvalidOperationException>(() => ctx.TakeStartup<object>());
        Assert.Throws<InvalidOperationException>(() => ctx.StartupAssemblies<object>());
        Assert.Throws<InvalidOperationException>(() => new CommandContext([]).TakeStartup<object>());
    }
}
