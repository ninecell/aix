using Xunit;

using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// DependencyTable.Build: 读引用表, 重名报错, 拓扑排序(被依赖的在前)
public class DependencyTableTests
{
    public DependencyTableTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 排序_A引用B_被依赖的在前()
    {
        var table = DependencyTable.Build([Samples.A, Samples.B]);

        // SampleA 引用 SampleB: B 先就位, A 的名册快照里才有 B
        Assert.Equal(["SampleB", "SampleA"], table.Ordered.Select(m => m.Name));
    }

    [Fact]
    public void 排序_互不相干的_各自就位()
    {
        var table = DependencyTable.Build([Samples.B, Samples.C]);

        // 谁也不依赖谁: 按清单顺序原样就位
        Assert.Equal(["SampleB", "SampleC"], table.Ordered.Select(m => m.Name));
    }

    [Fact]
    public void 引用表_元数据原样_含名单外的()
    {
        var table = DependencyTable.Build([Samples.A, Samples.B]);

        // 名单内的依赖 + 框架件都在, 不过滤——装载对账要拿全量判断缺没缺
        Assert.Contains("SampleB", table.Refs["SampleA"]);
        Assert.Contains("System.Runtime", table.Refs["SampleA"]);
    }

    [Fact]
    public void 排序_名字取自程序集内部_不看文件名()
    {
        // 把 SampleB.dll 复制成别的文件名, 条目名仍是程序集自己的名字
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        var table = DependencyTable.Build([renamed]);

        Assert.Equal("SampleB", Assert.Single(table.Ordered).Name);
    }

    [Fact]
    public void 排序_清单里重名_报错()
    {
        // 同一个程序集复制成两个文件名, 元数据里的名字一样, 直接报
        var copy = Path.Combine(TempDir.Create(), "SampleB2.dll");
        File.Copy(Samples.B, copy, true);

        var e = Assert.Throws<Exception>(() => DependencyTable.Build([Samples.B, copy]));
        Assert.Contains("duplicate assembly name 'SampleB'", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        var e = Assert.ThrowsAny<Exception>(() => DependencyTable.Build([missing]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<Exception>(() => DependencyTable.Build([fake]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }
}
