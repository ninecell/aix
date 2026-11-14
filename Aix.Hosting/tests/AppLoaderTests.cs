using System.Reflection;
using Xunit;

using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// AppLoader.Load: 路径必须是全路径 -> 依赖表 -> 名字已被默认 ALC 一侧占用的报错
// -> 名册逐个装载, 每个 dll 一个 ALC(同名重装=旧的退役)
// 热更装载(Upgrade)单测在 UpgradeTests
public class AppLoaderTests
{
    public AppLoaderTests()
    {
        Samples.RequireAll();
    }

    private static void Load(params string[] files) => AppLoader.Load([], files);

    // 名册是进程级静态的, 测试各自用不重叠的样例组合, 断言只看自己的 key
    [Fact]
    public void 装载_每个dll一个ALC_依赖走名册快照()
    {
        Load(Samples.A, Samples.B);

        var alcA = Registry.Running["SampleA"];
        var alcB = Registry.Running["SampleB"];
        Assert.NotSame(alcA, alcB);
        Assert.True(alcA.IsCollectible);
        // ALC 名字就是 dll 名, 排查问题时能在诊断里认出来
        Assert.Equal("SampleA", alcA.Name);
        // 各自 ALC 里只有自己; A 解析 B 走的是名册快照(B 被依赖, 拓扑序在先, 登记也先)
        Assert.Single(alcA.Assemblies);
        Assert.Single(alcB.Assemblies);
        // 真装载到位: A 调 B(运行期解析走快照) 通
        var asmA = alcA.Assemblies.Single();
        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
    }

    [Fact]
    public void 装载_同一个清单装两遍_旧ALC进退役表()
    {
        Load(Samples.C);
        var first = Registry.Running["SampleC"];

        Load(Samples.C);

        // 退役的必须是第一次那个, 不是把新装的错拿去退役
        Assert.Contains(first, Registry.Retired);
        Assert.NotSame(first, Registry.Running["SampleC"]);
    }

    [Fact]
    public void 装载_相对路径_报错()
    {
        var e = Assert.ThrowsAny<Exception>(() => Load("apps/SampleA.dll"));
        Assert.Contains("not absolute", e.Message);
    }

    [Fact]
    public void 装载_名单里有测试目录下的dll_被拒()
    {
        // xunit.core.dll 就在测试进程的目录里, 名字归默认 ALC 一侧管
        var xunit = Path.Combine(AppContext.BaseDirectory, "xunit.core.dll");
        var e = Assert.ThrowsAny<Exception>(() => Load(xunit));
        Assert.Contains("already taken", e.Message);
    }

    [Fact]
    public void 装载_文件不存在_报读元数据失败()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符, 换平台跑也不跑偏到"不是全路径"
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        var e = Assert.ThrowsAny<Exception>(() => Load(missing));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }

    [Fact]
    public void 装载_缺依赖_装载期对账报错()
    {
        // 只装 SampleA 不装它引用的 SampleB: 名册里没有, 默认侧也不收, 当场报;
        // 不对账就要等运行期 JIT 才以 FileNotFound 炸出, 离装载现场太远
        Registry.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => Load(Samples.A));
            Assert.Contains("'SampleB' referenced by 'SampleA' is not in the manifest", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    // 触碰名册的测试各自清场: Registry 是进程级静态, 不清会串到别的测试
    [Fact]
    public void 装载_libs与apps_各进各的ALC()
    {
        Registry.Clear();
        try
        {
            AppLoader.Load([Samples.B], [Samples.A]);

            // SampleA 是 app; SampleB 按 libs 装, 也是名册条目但永不热更
            var appAlc = Registry.Running["SampleA"];
            Assert.True(Registry.TryGet("SampleB", out var libB));
            Assert.True(Registry.IsLib("SampleB"));
            Assert.False(Registry.IsLib("SampleA"));
            Assert.DoesNotContain(libB, appAlc.Assemblies);

            // 业务代码用到 SampleB 时, 运行时从名册快照拿到 libs 那份, 业务 ALC 里不多出一个
            var asmA = appAlc.Assemblies.Single(a => a.GetName().Name == "SampleA");
            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            Assert.Single(appAlc.Assemblies);

            // 总表(Discover 扫的)两边都在, libs 那份就是名册里的实例
            var all = AppLoader.Assemblies();
            Assert.Contains(asmA, all);
            Assert.Contains(libB, all);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_libs装两遍_报已装载()
    {
        Registry.Clear();
        try
        {
            AppLoader.Load([Samples.C], []);
            var e = Assert.ThrowsAny<Exception>(() => AppLoader.Load([Samples.C], []));
            Assert.Contains("already loaded", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_libs与apps同名_报两边都配了()
    {
        Registry.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => AppLoader.Load([Samples.C], [Samples.C]));
            Assert.Contains("both libs and apps", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发"快照路由"的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }
}
