using Xunit;

using Aix.Hosting.Configs;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// AppLoader.Load: 门禁 -> 分组 -> 拒收默认侧 -> 一组一个 ALC(AssemblyLoadContext), 同 key 换版旧的退役
public class AppLoaderTests
{
    public AppLoaderTests()
    {
        Samples.RequireAll();
    }

    private static void Load(params string[] files) => AppLoader.Load(new Manifest("game", [.. files]));

    // 登记表是进程级静态的, 测试各自用不重叠的样例组合, 断言只看自己的 key
    [Fact]
    public void 装载_互相依赖的一组_共一个ALC()
    {
        Load(Samples.A, Samples.B);

        var alc = AppLoader.RunningGroups["SampleA;SampleB"];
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
        var first = AppLoader.RunningGroups["SampleC"];

        Load(Samples.C);

        // 退役的必须是第一次那个, 不是把新装的错拿去退役
        Assert.Contains(first, AppLoader.RetiredGroups);
        Assert.NotSame(first, AppLoader.RunningGroups["SampleC"]);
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
}
