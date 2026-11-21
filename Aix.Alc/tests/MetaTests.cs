using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Meta.Read: 只读元数据不加载。名字/Mvid/引用表都取自程序集内部, 与文件名无关
// (Dependencies.Resolve 并进 Registry 后, 纯读表的那部分行为在这钉)
public class MetaTests
{
    public MetaTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 读表_名字取自程序集内部_不看文件名()
    {
        // 把 SampleB.dll 复制成别的文件名, 条目名仍是程序集自己的名字
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        Assert.Equal("SampleB", Meta.Read(renamed).Name);
    }

    [Fact]
    public void 读表_引用表元数据原样_含名单外的()
    {
        var refs = Meta.Read(Samples.A).Refs;

        // 名单内的依赖 + 框架件都在, 不过滤——装载对账要拿全量判断缺没缺
        Assert.Contains("SampleB", refs);
        Assert.Contains("System.Runtime", refs);
    }

    [Fact]
    public void 读表_Mvid是编译器产物_非空()
    {
        // Module Version Id: 每次编译现生成, 同名同版本的不同编译产物也能分辨
        Assert.NotEqual(Guid.Empty, Meta.Read(Samples.A).Mvid);
    }

    [Fact]
    public void 读表_相对路径_报错()
    {
        var e = Assert.ThrowsAny<Exception>(() => Meta.Read("apps/SampleA.dll"));
        Assert.Contains("not absolute", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        var e = Assert.ThrowsAny<Exception>(() => Meta.Read(missing));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<Exception>(() => Meta.Read(fake));
        Assert.Contains("failed to read assembly metadata", e.Message);
    }
}
