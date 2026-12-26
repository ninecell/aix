using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 验证从文件中读取的程序集标识和直接依赖。
public class MetaTests
{
    public MetaTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 读表_名字取自程序集内部_不看文件名()
    {
        // 更改文件名不会改变程序集内部声明的名称。
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        Assert.Equal("SampleB", Metadata.Read(renamed).Name.Name);
    }

    [Fact]
    public void 读表_引用表元数据原样_含名单外的()
    {
        var refs = Metadata.Read(Samples.A).Refs.Select(r => r.Name).ToList();

        // 读取引用表时不筛选依赖，业务库和运行时程序集都应保留。
        Assert.Contains("SampleB", refs);
        Assert.Contains("System.Runtime", refs);
    }

    [Fact]
    public void 读表_Mvid是编译器产物_非空()
    {
        // 模块版本标识来自文件中的模块声明。
        Assert.NotEqual(Guid.Empty, Metadata.Read(Samples.A).Guid);
    }

    [Fact]
    public void 读表_相对路径_报错()
    {
        var e = Assert.ThrowsAny<Exception>(() => Metadata.Read("apps/SampleA.dll"));
        Assert.Contains("not absolute", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 目录不存在和文件不存在都会抛出 IOException 的子类。
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        Assert.ThrowsAny<IOException>(() => Metadata.Read(missing));
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<BadImageFormatException>(() => Metadata.Read(fake));
        Assert.Contains("invalid assembly", e.Message);
        Assert.Contains(fake, e.Message);
    }
}
