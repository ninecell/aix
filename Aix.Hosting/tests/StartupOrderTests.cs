using Xunit;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// StartupOrder: 编排清单展开成启动顺序(闭包拉起 + 拓扑排序 + 对账)
// 登记表用字典快照直接造,不依赖全局 Meta 表
public class StartupOrderTests
{
    // 全部单例的登记表;(kind, 依赖...)
    private static Dictionary<string, (string[] Depends, bool Singleton)> Registry(
        params (string Kind, string[] Depends)[] rows)
    {
        return rows.ToDictionary(r => r.Kind, r => (r.Depends, true));
    }

    private static ServiceEntry Entry(string kind)
    {
        return kind;
    }

    [Fact]
    public void 依赖链_依赖在前()
    {
        var registry = Registry(("a", ["b"]), ("b", ["c"]), ("c", Array.Empty<string>()));

        var order = StartupOrder.Expand([Entry("a")], registry);

        Assert.Equal(["c", "b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 空清单_报错()
    {
        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([], Registry(("a", Array.Empty<string>()))));

        Assert.Contains("orchestration is empty", e.Message);
    }

    [Fact]
    public void 闭包拉起_清单没列的依赖也进来()
    {
        var registry = Registry(("a", ["b"]), ("b", Array.Empty<string>()));

        var order = StartupOrder.Expand([Entry("a")], registry);

        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目级依赖_替换声明()
    {
        // 登记表声明 a 依赖 b;条目上写了依赖 c,以条目为准,b 不再拉起
        var registry = Registry(("a", ["b"]), ("b", Array.Empty<string>()), ("c", Array.Empty<string>()));
        var entry = "a".Depends("c");

        var order = StartupOrder.Expand([entry], registry);

        Assert.Equal(["c", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 菱形依赖_公共依赖只起一次()
    {
        var registry = Registry(
            ("d", ["b", "c"]), ("b", ["a"]), ("c", ["a"]), ("a", Array.Empty<string>()));

        var order = StartupOrder.Expand([Entry("d")], registry);

        Assert.Equal(["a", "b", "c", "d"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 显式条目被闭包重复拉到_去重且保留args()
    {
        var registry = Registry(("a", ["b"]), ("b", Array.Empty<string>()));
        var withArgs = "a".Args(7777);

        var order = StartupOrder.Expand([Entry("b"), withArgs], registry);

        // a 只起一次,且是带着 args 的那份显式条目
        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
        Assert.Equal(7777, order[1].Args);
    }

    [Fact]
    public void 同一kind列两次_报错()
    {
        var registry = Registry(("a", Array.Empty<string>()));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a"), Entry("a")], registry));

        Assert.Contains("listed twice", e.Message);
    }

    [Fact]
    public void 依赖的kind不在登记表_报错点名两边()
    {
        var registry = Registry(("a", ["missing"]));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("depends on missing", e.Message);
        Assert.Contains("not registered", e.Message);
    }

    [Fact]
    public void 清单里的kind不在登记表_报错()
    {
        var registry = Registry(("a", Array.Empty<string>()));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("nope")], registry));

        Assert.Contains("not registered: nope", e.Message);
    }

    [Fact]
    public void 依赖了非单例_报错()
    {
        var registry = new Dictionary<string, (string[] Depends, bool Singleton)>
        {
            ["a"] = (["multi"], true),
            ["multi"] = ([], false)
        };

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("multi", e.Message);
        Assert.Contains("not a singleton", e.Message);
    }

    [Fact]
    public void 成环_报出环路径()
    {
        var registry = Registry(("a", ["b"]), ("b", ["c"]), ("c", ["a"]));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("cycle", e.Message);
        Assert.Contains("a -> b -> c -> a", e.Message);
    }

    [Fact]
    public void 自依赖_也当环报()
    {
        var registry = Registry(("a", ["a"]));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("a -> a", e.Message);
    }
}
