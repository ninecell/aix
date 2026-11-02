using Xunit;

using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// DependencyGroups.Build: 读引用表, 把互相依赖的并成一组
public class DependencyGroupsTests
{
    public DependencyGroupsTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 分组_A引用B_并成一组()
    {
        var groups = DependencyGroups.Build([Samples.A, Samples.B]);

        var group = Assert.Single(groups);
        Assert.Equal(2, group.Count);
        Assert.Equal(["SampleA", "SampleB"],
            group.Select(m => m.Name).OrderBy(n => n));
    }

    [Fact]
    public void 分组_互不相干的_各成一组()
    {
        var groups = DependencyGroups.Build([Samples.B, Samples.C]);

        Assert.Equal(2, groups.Count);
        Assert.All(groups, g => Assert.Single(g));
        Assert.Equal(["SampleB", "SampleC"],
            groups.SelectMany(g => g).Select(m => m.Name).OrderBy(n => n));
    }

    [Fact]
    public void 分组_名字取自程序集内部_不看文件名()
    {
        // 把 SampleB.dll 复制成别的文件名, 组员名仍是程序集自己的名字
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        var groups = DependencyGroups.Build([renamed]);

        Assert.Equal("SampleB", Assert.Single(Assert.Single(groups)).Name);
    }

    [Fact]
    public void 分组_清单里重名_报错()
    {
        // 同一个程序集复制成两个文件名, 元数据里的名字一样, 直接报
        var copy = Path.Combine(TempDir.Create(), "SampleB2.dll");
        File.Copy(Samples.B, copy, true);

        var e = Assert.Throws<Exception>(() => DependencyGroups.Build([Samples.B, copy]));
        Assert.Contains("duplicate assembly name 'SampleB'", e.Message);
    }

    [Fact]
    public void 分组_文件不存在_报错()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        var e = Assert.ThrowsAny<Exception>(() => DependencyGroups.Build([missing]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }

    [Fact]
    public void 分组_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<Exception>(() => DependencyGroups.Build([fake]));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }
}
