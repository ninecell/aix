using System.Reflection;
using Xunit;

using Aix.Hosting.Configs;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// AppLoader.Load: 路径必须是全路径 -> 按引用分组 -> 名字已被默认 ALC 一侧占用的报错
// -> libs/apps 各自的 ALC(AssemblyLoadContext), 同 key 换版旧的退役
public class AppLoaderTests
{
    public AppLoaderTests()
    {
        Samples.RequireAll();
    }

    private static void Load(params string[] files) => AppLoader.Load([], files);

    // 登记表是进程级静态的, 测试各自用不重叠的样例组合, 断言只看自己的 key
    [Fact]
    public void 装载_互相依赖的一组_共一个ALC()
    {
        Load(Samples.A, Samples.B);

        var alc = AppAssemblies.RunningGroups["SampleA;SampleB"];
        Assert.True(alc.IsCollectible);
        // 组员名排序拼串, 也是 ALC 的名字, 排查问题时能在诊断里认出来
        Assert.Equal("SampleA;SampleB", alc.Name);
        // 真装载到位: 两个组员都在这个 ALC 里, 不只是登记表有了 key
        Assert.Equal(2, alc.Assemblies.Count());
    }

    [Fact]
    public void 装载_同一个清单装两遍_旧ALC进退役表()
    {
        Load(Samples.C);
        var first = AppAssemblies.RunningGroups["SampleC"];

        Load(Samples.C);

        // 退役的必须是第一次那个, 不是把新装的错拿去退役
        Assert.Contains(first, AppAssemblies.RetiredGroups);
        Assert.NotSame(first, AppAssemblies.RunningGroups["SampleC"]);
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

    // 触碰 libs 登记表的测试各自清场: LibAssemblies 是进程级静态, 不清会串到别的测试
    [Fact]
    public void 装载_libs与apps_各进各的ALC()
    {
        LibAssemblies.Clear();
        try
        {
            AppLoader.Load([Samples.B], [Samples.A]);

            // SampleA 是 app 组; SampleB 按 libs 装,不进 Running
            Assert.Contains("SampleA", AppAssemblies.RunningGroups.Keys);
            Assert.DoesNotContain("SampleB", AppAssemblies.RunningGroups.Keys);
            // libs 那份没被装进业务 ALC
            var appAlc = AppAssemblies.RunningGroups["SampleA"];
            Assert.True(LibAssemblies.TryGet("SampleB", out var libB));
            Assert.DoesNotContain(libB, appAlc.Assemblies);

            // 业务代码用到 SampleB 时,运行时从登记表拿到 libs 那份,业务 ALC 里不多出一个
            var asmA = appAlc.Assemblies.Single(a => a.GetName().Name == "SampleA");
            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            Assert.Single(appAlc.Assemblies);

            // 总表(Discover 扫的)两边都在,libs 那份就是登记表里的实例
            var all = AppLoader.Assemblies();
            Assert.Contains(asmA, all);
            Assert.Contains(libB, all);
        }
        finally
        {
            LibAssemblies.Clear();
        }
    }

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发"组外查 libs 登记表"的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 装载_libs装两遍_报已装载()
    {
        LibAssemblies.Clear();
        try
        {
            AppLoader.Load([Samples.C], []);
            var e = Assert.ThrowsAny<Exception>(() => AppLoader.Load([Samples.C], []));
            Assert.Contains("already loaded", e.Message);
        }
        finally
        {
            LibAssemblies.Clear();
        }
    }

    [Fact]
    public void 装载_libs与apps同名_报两边都配了()
    {
        LibAssemblies.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => AppLoader.Load([Samples.C], [Samples.C]));
            Assert.Contains("both libs and apps", e.Message);
        }
        finally
        {
            LibAssemblies.Clear();
        }
    }
}
