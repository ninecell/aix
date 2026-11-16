using Xunit;
using Aix.Hosting.Assemblies;

namespace Aix.Hosting.Tests;

// Dependencies.Build: 读引用表, 重名报错, 拓扑排序(被依赖的在前)
public class DependenciesTests
{
    public DependenciesTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 排序_A引用B_被依赖的在前()
    {
        var infos = Dependencies.Resolve([Samples.A, Samples.B]);

        // SampleA 引用 SampleB: B 先就位, A 的名册快照里才有 B
        Assert.Equal(["SampleB", "SampleA"], infos.Select(m => m.Name));
    }

    [Fact]
    public void 排序_互不相干的_各自就位()
    {
        var infos = Dependencies.Resolve([Samples.B, Samples.C]);

        // 谁也不依赖谁: 按清单顺序原样就位
        Assert.Equal(["SampleB", "SampleC"], infos.Select(m => m.Name));
    }

    [Fact]
    public void 引用表_元数据原样_含名单外的()
    {
        var infos = Dependencies.Resolve([Samples.A, Samples.B]);

        // 名单内的依赖 + 框架件都在, 不过滤——装载对账要拿全量判断缺没缺
        var refsOfA = infos.Single(m => m.Name == "SampleA").Refs;
        Assert.Contains("SampleB", refsOfA);
        Assert.Contains("System.Runtime", refsOfA);
    }

    [Fact]
    public void 排序_名字取自程序集内部_不看文件名()
    {
        // 把 SampleB.dll 复制成别的文件名, 条目名仍是程序集自己的名字
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        var infos = Dependencies.Resolve([renamed]);

        Assert.Equal("SampleB", Assert.Single(infos).Name);
    }

    [Fact]
    public void 排序_清单里重名_报错()
    {
        // 同一个程序集复制成两个文件名, 元数据里的名字一样, 直接报
        var copy = Path.Combine(TempDir.Create(), "SampleB2.dll");
        File.Copy(Samples.B, copy, true);

        var e = Assert.Throws<Exception>(() => Dependencies.Resolve([Samples.B, copy]));
        Assert.Contains("duplicate assembly name 'SampleB'", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        var e = Assert.ThrowsAny<Exception>(() => Dependencies.Resolve([missing]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<Exception>(() => Dependencies.Resolve([fake]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }
}
