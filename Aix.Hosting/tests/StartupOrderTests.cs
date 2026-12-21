using Xunit;
using Aix.Annos;
using Aix.Service;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// StartupOrder: 编排清单展开成启动顺序(依赖补全 + 累计权重排序 + 对账)
// 用内嵌类型的声明构造排序输入，只读特性，不登记服务实例。
public class StartupOrderTests
{
    // 链:a → b → c
    [ServiceDescriptorAttribute("a", Depends = ["b"])] private sealed class A;
    [ServiceDescriptorAttribute("b", Depends = ["c"])] private sealed class B;
    [ServiceDescriptorAttribute("c")] private sealed class C;

    // 菱形:d → [e, f],e/f 都依赖 g
    [ServiceDescriptorAttribute("d", Depends = ["e", "f"])] private sealed class D;
    [ServiceDescriptorAttribute("e", Depends = ["g"])] private sealed class E;
    [ServiceDescriptorAttribute("f", Depends = ["g"])] private sealed class F;
    [ServiceDescriptorAttribute("g")] private sealed class G;

    // 最小依赖对:r 依赖 q
    [ServiceDescriptorAttribute("r", Depends = ["q"])] private sealed class R;
    [ServiceDescriptorAttribute("q")] private sealed class Q;

    // 互不相干的三个,z 声明大权重
    [ServiceDescriptorAttribute("x")] private sealed class X;
    [ServiceDescriptorAttribute("y")] private sealed class Y;
    [ServiceDescriptorAttribute("z", Weight = 9)] private sealed class Z;

    // 声明的权重小于 1
    [ServiceDescriptorAttribute("w0", Weight = 0)] private sealed class W0;

    // n 声明大权重
    [ServiceDescriptorAttribute("n", Weight = 9)] private sealed class N;

    // m 依赖一个不存在的 kind
    [ServiceDescriptorAttribute("m", Depends = ["missing"])] private sealed class M;

    // p 依赖多实例 multi
    [ServiceDescriptorAttribute("p", Depends = ["multi"])] private sealed class P;
    [ServiceDescriptorAttribute("multi", Amount = 2)] private sealed class Multi;

    // 环:u → v → w → u
    [ServiceDescriptorAttribute("u", Depends = ["v"])] private sealed class U;
    [ServiceDescriptorAttribute("v", Depends = ["w"])] private sealed class V;
    [ServiceDescriptorAttribute("w", Depends = ["u"])] private sealed class W;

    // 自依赖
    [ServiceDescriptorAttribute("s", Depends = ["s"])] private sealed class S;

    // 重复依赖边
    [ServiceDescriptorAttribute("dd", Depends = ["q", "q"])] private sealed class Dd;

    private static Dictionary<string, ServiceDescriptor> Registry(params Type[] types)
    {
        var registry = new Dictionary<string, ServiceDescriptor>();
        foreach (var type in types)
        {
            var meta = ServiceDescriptor.Resolve(type);
            // 撞 kind 当场报,别让被遮蔽的类以"not registered"的面目绕远
            if (!registry.TryAdd(meta.Kind, meta))
                throw new Exception($"duplicate kind in test registry: {meta.Kind}");
        }
        return registry;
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
        // 声明 a 依赖 b;条目上写了依赖 c,以条目为准,b 不再拉起
        var entry = new ServiceEntry("a") { Depends = ["c"] };

        var order = StartupOrder.Expand([entry], Registry(typeof(A), typeof(B), typeof(C)));

        Assert.Equal(["c", "a"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 菱形依赖_公共依赖只起一次()
    {
        var order = StartupOrder.Expand([Entry("d")], Registry(typeof(D), typeof(E), typeof(F), typeof(G)));

        Assert.Equal(["g", "e", "f", "d"], order.Select(e => e.Kind));
        // 累计权重:g 把 e、f 两支都吃进来(1+2+2=5);e、f 各吃 d(1+1=2);d 自己 1
        Assert.Equal([5L, 2L, 2L, 1L], order.Select(e => e.Weight!.Value));
    }

    [Fact]
    public void 显式条目被依赖补全重复拉到_去重()
    {
        // r 显式列出且带条目级空依赖(替换声明的 [q]):只起一次,显式那份的补充保留
        var explicitEntry = new ServiceEntry("r") { Depends = [] };

        var order = StartupOrder.Expand([Entry("q"), explicitEntry], Registry(typeof(R), typeof(Q)));

        Assert.Equal(["q", "r"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 显式条目的种子_去重后照进累计()
    {
        // r 被显式列出且带条目级种子 7(覆盖声明的默认 1);q 吃进 r 的累计 = 1 + 7 = 8,
        // 依赖天然在前,r 的累计就是种子本身(无人依赖它)
        var withWeight = new ServiceEntry("r") { Weight = 7 };

        var order = StartupOrder.Expand([Entry("q"), withWeight], Registry(typeof(R), typeof(Q)));

        Assert.Equal(["q", "r"], order.Select(e => e.Kind));
        Assert.Equal(8, order[0].Weight);
        Assert.Equal(7, order[1].Weight);
    }

    [Fact]
    public void 累计大的先起()
    {
        // 三个互不相干的服务,谁也不依赖谁,全靠累计分先后:
        // z 的种子 9 最大先起;x、y 同为 1,按发现序 x 在前
        var order = StartupOrder.Expand(
            [Entry("x"), Entry("y"), Entry("z")], Registry(typeof(X), typeof(Y), typeof(Z)));

        Assert.Equal(["z", "x", "y"], order.Select(e => e.Kind));
    }

    [Fact]
    public void 条目种子覆盖声明值()
    {
        // 声明 n 种子 9;条目写 3,以条目为准,n 的累计 3 压过种子 1 的 c,排前面
        var entry = new ServiceEntry("n") { Weight = 3 };

        var order = StartupOrder.Expand([entry, Entry("c")], Registry(typeof(N), typeof(C)));

        Assert.Equal(["n", "c"], order.Select(e => e.Kind));
        Assert.Equal(3, order[0].Weight);
    }

    [Fact]
    public void 声明的权重小于1_报错()
    {
        // 负数/零的种子会把自己排到依赖前面去,登记时就拦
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
        // 同一条边列两次会让累计把被依赖方吃两遍,门口报
        var e = Assert.Throws<Exception>(() =>
            StartupOrder.Expand([Entry("dd")], Registry(typeof(Dd), typeof(Q))));

        Assert.Contains("duplicate dependencies", e.Message);
        Assert.Contains("q, q", e.Message);
    }

    [Fact]
    public void 启动顺序表_标题表头与各行依序排出()
    {
        var registry = Registry(typeof(A), typeof(B), typeof(C));
        // 条目级种子 5 覆盖声明值 1;a 声明依赖 b。
        // 累计:a = 种子 5;b = 1 + 5 = 6;c = 1 + 6 = 7(被依赖的吃依赖方的质量)
        var order = StartupOrder.Expand([new ServiceEntry("a") { Weight = 5 }], registry);

        var table = StartupOrder.Table(order);

        var lines = table.Split('\n');
        // 表自带标题行(表头即首行,不再有前置引子),之后是分隔行,再之后每行按空白切开逐列对:
        // 序号, kind, 累计权重, 实例数, 有效依赖(没有依赖的行没有第五列)。
        // 多依赖列是 "x, y",按空白切会得到 "x," 与 "y" 两截,断言多依赖行时按此预期
        Assert.Equal(["#", "Kind", "Weight", "Amount", "Depends"],
            lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var rows = lines.Skip(2)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToArray();
        Assert.Equal(["1", "c", "7", "1"], rows[0]);
        Assert.Equal(["2", "b", "6", "1", "c"], rows[1]);
        Assert.Equal(["3", "a", "5", "1", "b"], rows[2]);
    }

    [Fact]
    public void 展开条目_实例数声明值复写进输出条目()
    {
        // 多实例服务直接列进清单(依赖边只能挂单例,multi 不能走 [ServiceDescriptorAttribute(Depends)] 进依赖补全):
        // 声明的 Amount = 2 复写进输出条目,表里照排,不回登记表查
        var order = StartupOrder.Expand([Entry("multi")], Registry(typeof(Multi)));

        var entry = Assert.Single(order);
        Assert.Equal(2, entry.Amount);
        Assert.Equal(["1", "multi", "1", "2"],
            StartupOrder.Table(order).Split('\n').Skip(2).Single()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
