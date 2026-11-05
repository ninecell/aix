using Xunit;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// StartupOrder: 编排清单展开成启动顺序(闭包拉起 + 拓扑排序 + 权重微调 + 对账)
// 登记表用字典快照直接造,不依赖全局 Meta 表
public class StartupOrderTests
{
    // 全部单例的登记表;(kind, 依赖..., 权重)。权重默认 1,对齐 [Service(Weight)] 的默认值
    private static Dictionary<string, (string[] Depends, bool Singleton, int Weight)> Registry(
        params (string Kind, string[] Depends, int Weight)[] rows)
    {
        return rows.ToDictionary(r => r.Kind, r => (r.Depends, true, r.Weight));
    }

    private static ServiceEntry Entry(string kind)
    {
        return kind;
    }

    [Fact]
    public void 依赖链_依赖在前()
    {
        var registry = Registry(("a", ["b"], 1), ("b", ["c"], 1), ("c", Array.Empty<string>(), 1));

        var order = StartupOrder.Expand([Entry("a")], registry);

        Assert.Equal(["c", "b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 空清单_报错()
    {
        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([], Registry(("a", Array.Empty<string>(), 1))));

        Assert.Contains("orchestration is empty", e.Message);
    }

    [Fact]
    public void 闭包拉起_清单没列的依赖也进来()
    {
        var registry = Registry(("a", ["b"], 1), ("b", Array.Empty<string>(), 1));

        var order = StartupOrder.Expand([Entry("a")], registry);

        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目级依赖_替换声明()
    {
        // 登记表声明 a 依赖 b;条目上写了依赖 c,以条目为准,b 不再拉起
        var registry = Registry(("a", ["b"], 1), ("b", Array.Empty<string>(), 1), ("c", Array.Empty<string>(), 1));
        var entry = new ServiceEntry("a") { Depends = ["c"] };

        var order = StartupOrder.Expand([entry], registry);

        Assert.Equal(["c", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 菱形依赖_公共依赖只起一次()
    {
        var registry = Registry(
            ("d", ["b", "c"], 1), ("b", ["a"], 1), ("c", ["a"], 1), ("a", Array.Empty<string>(), 1));

        var order = StartupOrder.Expand([Entry("d")], registry);

        Assert.Equal(["a", "b", "c", "d"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 显式条目被闭包重复拉到_去重()
    {
        // a 同时被显式列出、又是别的服务的依赖:只起一次,显式那份的条目级补充(这里摘干净了依赖)保留
        var registry = Registry(("a", ["b"], 1), ("b", Array.Empty<string>(), 1));
        var explicitEntry = new ServiceEntry("a") { Depends = [] };

        var order = StartupOrder.Expand([Entry("b"), explicitEntry], registry);

        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 显式条目的权重_去重后保留()
    {
        // a 被显式列出且带条目级权重;闭包重复拉到时,留下的显式那份带着权重。
        // a 依赖 b 是硬约束:权重再小,b 仍排在它前面
        var registry = Registry(("a", ["b"], 1), ("b", Array.Empty<string>(), 1));
        var withWeight = new ServiceEntry("a") { Weight = -100 };

        var order = StartupOrder.Expand([Entry("b"), withWeight], registry);

        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
        Assert.Equal(-100, order[1].Weight);
    }

    [Fact]
    public void 就绪服务里权重小的先起()
    {
        // 三个互不相干的服务,同批就绪:权重小的先,同权重按发现序
        var registry = Registry(
            ("a", Array.Empty<string>(), 1), ("b", Array.Empty<string>(), -100), ("c", Array.Empty<string>(), 1));

        var order = StartupOrder.Expand([Entry("a"), Entry("b"), Entry("c")], registry);

        Assert.Equal(["b", "a", "c"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 权重不破依赖()
    {
        // a 权重最小,但它依赖 b:硬约束赢,a 只能等 b 排出去
        var registry = Registry(("a", ["b"], -100), ("b", Array.Empty<string>(), 1));

        var order = StartupOrder.Expand([Entry("a")], registry);

        Assert.Equal(["b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目权重覆盖声明值()
    {
        // 声明 a 权重 9;条目写 -100,以条目为准,压到声明权重 1 的 c 前面
        var registry = Registry(("a", Array.Empty<string>(), 9), ("c", Array.Empty<string>(), 1));
        var entry = new ServiceEntry("a") { Weight = -100 };

        var order = StartupOrder.Expand([entry, Entry("c")], registry);

        Assert.Equal(["a", "c"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 同一kind列两次_报错()
    {
        var registry = Registry(("a", Array.Empty<string>(), 1));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a"), Entry("a")], registry));

        Assert.Contains("listed twice", e.Message);
    }

    [Fact]
    public void 依赖的kind不在登记表_报错点名两边()
    {
        var registry = Registry(("a", ["missing"], 1));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("depends on missing", e.Message);
        Assert.Contains("not registered", e.Message);
    }

    [Fact]
    public void 清单里的kind不在登记表_报错()
    {
        var registry = Registry(("a", Array.Empty<string>(), 1));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("nope")], registry));

        Assert.Contains("not registered: nope", e.Message);
    }

    [Fact]
    public void 依赖了非单例_报错()
    {
        var registry = new Dictionary<string, (string[] Depends, bool Singleton, int Weight)>
        {
            ["a"] = (["multi"], true, 1),
            ["multi"] = ([], false, 1)
        };

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("multi", e.Message);
        Assert.Contains("not a singleton", e.Message);
    }

    [Fact]
    public void 成环_报出环路径()
    {
        var registry = Registry(("a", ["b"], 1), ("b", ["c"], 1), ("c", ["a"], 1));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("cycle", e.Message);
        Assert.Contains("a -> b -> c -> a", e.Message);
    }

    [Fact]
    public void 自依赖_也当环报()
    {
        var registry = Registry(("a", ["a"], 1));

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("a")], registry));

        Assert.Contains("a -> a", e.Message);
    }
}
