using Xunit;
using Aix.Core;
using Aix.Service;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// 检查服务依赖能否自动补齐，启动顺序是否符合累计权重，并验证无效声明的报错。
public class StartupOrderTests
{
    // 只列出 a 时，节点应沿依赖链补齐 b 和 c。
    [ServiceDescriptorAttribute("a", Depends = ["b"])] private sealed class A;
    [ServiceDescriptorAttribute("b", Depends = ["c"])] private sealed class B;
    [ServiceDescriptorAttribute("c")] private sealed class C;

    // d 通过 e 和 f 共同依赖 g，g 只启动一次，但两条路径都影响它的权重。
    [ServiceDescriptorAttribute("d", Depends = ["e", "f"])] private sealed class D;
    [ServiceDescriptorAttribute("e", Depends = ["g"])] private sealed class E;
    [ServiceDescriptorAttribute("f", Depends = ["g"])] private sealed class F;
    [ServiceDescriptorAttribute("g")] private sealed class G;

    // r 只依赖 q，便于区分自动补齐的依赖与显式指定的条目。
    [ServiceDescriptorAttribute("r", Depends = ["q"])] private sealed class R;
    [ServiceDescriptorAttribute("q")] private sealed class Q;

    // 三个服务互不依赖，z 权重较大，x 和 y 权重相同。
    [ServiceDescriptorAttribute("x")] private sealed class X;
    [ServiceDescriptorAttribute("y")] private sealed class Y;
    [ServiceDescriptorAttribute("z", Weight = 9)] private sealed class Z;

    // 声明的权重为 0，应在读取声明时被拒绝。
    [ServiceDescriptorAttribute("w0", Weight = 0)] private sealed class W0;

    // n 的声明权重用于检查编排条目能否覆盖默认取值。
    [ServiceDescriptorAttribute("n", Weight = 9)] private sealed class N;

    // m 依赖未登记的服务，错误信息应指出双方名称。
    [ServiceDescriptorAttribute("m", Depends = ["missing"])] private sealed class M;

    // multi 有两个实例，不能作为 p 的单例依赖。
    [ServiceDescriptorAttribute("p", Depends = ["multi"])] private sealed class P;
    [ServiceDescriptorAttribute("multi", Amount = 2)] private sealed class Multi;

    // 循环依赖应按实际依赖方向报告完整路径：u → v → w → u。
    [ServiceDescriptorAttribute("u", Depends = ["v"])] private sealed class U;
    [ServiceDescriptorAttribute("v", Depends = ["w"])] private sealed class V;
    [ServiceDescriptorAttribute("w", Depends = ["u"])] private sealed class W;

    // 服务依赖自身也属于循环依赖。
    [ServiceDescriptorAttribute("s", Depends = ["s"])] private sealed class S;

    // dd 重复声明同一个依赖，排序前应报告错误。
    [ServiceDescriptorAttribute("dd", Depends = ["q", "q"])] private sealed class Dd;

    // 根据测试类型的声明返回按名称查找服务的函数，未登记的名称对应 null。
    private static Func<string, ServiceDescriptor?> Registry(params Type[] types)
    {
        var registry = new Dictionary<string, ServiceDescriptor>();
        foreach (var type in types)
        {
            var meta = ServiceDescriptor.Resolve(type);
            // 如果同名声明互相覆盖，后续报错就会掩盖测试数据本身的问题。
            if (!registry.TryAdd(meta.Kind, meta))
                throw new Exception($"duplicate kind in test registry: {meta.Kind}");
        }
        return kind => registry.GetValueOrDefault(kind);
    }

    private static ServiceEntry Entry(string kind)
    {
        return kind;
    }

    [Fact]
    public void 依赖链_依赖在前()
    {
        var order = StartupOrder.Expand([Entry("a")], Registry(typeof(A), typeof(B), typeof(C)));

        Assert.Equal(["c", "b", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 空清单_报错()
    {
        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([], Registry(typeof(A))));

        Assert.Contains("orchestration is empty", e.Message);
    }

    [Fact]
    public void 依赖补全_清单没列的依赖也进来()
    {
        var order = StartupOrder.Expand([Entry("r")], Registry(typeof(R), typeof(Q)));

        Assert.Equal(["q", "r"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目级依赖_替换声明()
    {
        // a 原本依赖 b，改为依赖 c 后，b 不应再出现在启动清单中。
        var entry = new ServiceEntry("a") { Depends = ["c"] };

        var order = StartupOrder.Expand([entry], Registry(typeof(A), typeof(B), typeof(C)));

        Assert.Equal(["c", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 菱形依赖_公共依赖只起一次()
    {
        var order = StartupOrder.Expand([Entry("d")], Registry(typeof(D), typeof(E), typeof(F), typeof(G)));

        Assert.Equal(["g", "e", "f", "d"], order.Select(e => e.Kind));
        // 排序结果已有累计权重。e 和 f 各计入 d 的权重后均为 2，g 的权重为 1 + 2 + 2 = 5。
        Assert.Equal([5L, 2L, 2L, 1L], order.Select(e => e.Weight!.Value));
    }

    [Fact]
    public void 显式条目被依赖补全重复拉到_去重()
    {
        // 空数组取消了 r 对 q 的依赖，但 q 已单独列出，仍应保留。
        var explicitEntry = new ServiceEntry("r") { Depends = [] };

        var order = StartupOrder.Expand([Entry("q"), explicitEntry], Registry(typeof(R), typeof(Q)));

        Assert.Equal(["q", "r"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 显式条目的种子_去重后照进累计()
    {
        // r 的权重从 1 改为 7，已列出的 q 只应计入一次 r 的权重，累计为 8。
        var withWeight = new ServiceEntry("r") { Weight = 7 };

        var order = StartupOrder.Expand([Entry("q"), withWeight], Registry(typeof(R), typeof(Q)));

        Assert.Equal(["q", "r"], order.Select(e => e.Kind));
        Assert.Equal(8, order[0].Weight);
        Assert.Equal(7, order[1].Weight);
    }

    [Fact]
    public void 累计大的先起()
    {
        // z 权重最高，应先启动；x 和 y 同权重，应保留原顺序。
        var order = StartupOrder.Expand(
            [Entry("x"), Entry("y"), Entry("z")], Registry(typeof(X), typeof(Y), typeof(Z)));

        Assert.Equal(["z", "x", "y"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目种子覆盖声明值()
    {
        // n 的权重应从声明的 9 改为 3，仍高于 c 的 1。
        var entry = new ServiceEntry("n") { Weight = 3 };

        var order = StartupOrder.Expand([entry, Entry("c")], Registry(typeof(N), typeof(C)));

        Assert.Equal(["n", "c"], order.Select(e => e.Kind));
        Assert.Equal(3, order[0].Weight);
    }

    [Fact]
    public void 声明的权重小于1_报错()
    {
        // 声明本身不合法时，读取服务特性就应失败，无需等到排序。
        var e = Assert.Throws<Exception>(() => Registry(typeof(W0)));

        Assert.Equal($"'Weight' must be at least 1, service '{typeof(W0).FullName}'", e.Message);
    }

    [Fact]
    public void 条目权重小于1_报错()
    {
        var entry = new ServiceEntry("c") { Weight = 0 };

        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([entry], Registry(typeof(C))));

        Assert.Contains("weight must be at least 1", e.Message);
    }

    [Fact]
    public void 同一kind列两次_报错()
    {
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("a"), Entry("a")], Registry(typeof(A))));

        Assert.Contains("listed twice", e.Message);
    }

    [Fact]
    public void 依赖的kind不在登记表_报错点名两边()
    {
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("m")], Registry(typeof(M))));

        Assert.Contains("depends on missing", e.Message);
        Assert.Contains("not registered", e.Message);
    }

    [Fact]
    public void 清单里的kind不在登记表_报错()
    {
        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("nope")], Registry(typeof(A))));

        Assert.Contains("not registered: nope", e.Message);
    }

    [Fact]
    public void 依赖了非单例_报错()
    {
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("p")], Registry(typeof(P), typeof(Multi))));

        Assert.Contains("not a singleton", e.Message);
    }

    [Fact]
    public void 成环_报出环路径()
    {
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("u")], Registry(typeof(U), typeof(V), typeof(W))));

        Assert.Contains("cycle", e.Message);
        Assert.Contains("u -> v -> w -> u", e.Message);
    }

    [Fact]
    public void 自依赖_也当环报()
    {
        var e = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("s")], Registry(typeof(S))));

        Assert.Contains("s -> s", e.Message);
    }

    [Fact]
    public void 依赖写重了_报错()
    {
        // 重复依赖会使 q 多计一次 dd 的权重，因此要在计算前拒绝。
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("dd")], Registry(typeof(Dd), typeof(Q))));

        Assert.Contains("duplicate dependencies", e.Message);
        Assert.Contains("q, q", e.Message);
    }

    [Fact]
    public void 启动顺序表_标题表头与各行依序排出()
    {
        var registry = Registry(typeof(A), typeof(B), typeof(C));
        // a 的权重改为 5 后，沿依赖链累计得到 b 为 6、c 为 7。
        var order = StartupOrder.Expand([new ServiceEntry("a") { Weight = 5 }], registry);

        var table = StartupOrder.Table(order);

        var lines = table.Split('\n');
        // 按空白拆分数据行后，c 因为没有依赖而只有四列。
        Assert.Equal(["#", "Kind", "Weight", "Amount", "Depends"],
            lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var rows = lines.Skip(2)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToArray();
        Assert.Equal(["1", "c", "7", "1"], rows[0]);
        Assert.Equal(["2", "b", "6", "1", "c"], rows[1]);
        Assert.Equal(["3", "a", "5", "1", "b"], rows[2]);
    }

    [ServiceDescriptorAttribute("dynamic", Amount = 0)] private sealed class Dynamic;

    [Fact]
    public void 仅供动态创建的服务不能列入自动启动清单()
    {
        var error = Assert.Throws<Exception>(() => StartupOrder.Expand([Entry("dynamic")], Registry(typeof(Dynamic))));
        Assert.Contains("dynamic with amount 0", error.Message);
    }

    [Fact]
    public void 展开条目_实例数声明值复写进输出条目()
    {
        // 多实例服务不能作为依赖自动补齐，必须显式列出，启动表应保留声明的实例数。
        var order = StartupOrder.Expand([Entry("multi")], Registry(typeof(Multi)));

        var entry = Assert.Single(order);
        Assert.Equal(2, entry.Amount);
        Assert.Equal(["1", "multi", "1", "2"],
            StartupOrder.Table(order).Split('\n').Skip(2).Single()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
