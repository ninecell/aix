using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 验证从文件中读取的程序集标识和直接依赖。
public class AssemblyImageTests
{
    public AssemblyImageTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 单个装载错误保留原始异常_换行不代表问题清单()
    {
        var cause = new IOException("read failed");
        var error = new AlcException("load failed\nsecond line", cause);
        Assert.Same(cause, error.InnerException);
        Assert.Empty(error.Problems);
    }

    [Fact]
    public void 汇总问题保留顺序和快照_单条问题也能按清单读取()
    {
        var problems = new List<string> { "first" };
        var single = new AlcException(problems);
        problems.Add("second");
        var multiple = new AlcException(problems);
        problems.Clear();

        Assert.Equal("first", Assert.Single(single.Problems));
        Assert.Equal(["first", "second"], multiple.Problems);
        Assert.Equal("first\nsecond", multiple.Message);
    }

    [Fact]
    public void 读表_名字取自程序集内部_不看文件名()
    {
        // 更改文件名不会改变程序集内部声明的名称。
        var renamed = Path.Combine(TempDir.Create(), "Renamed.dll");
        File.Copy(Samples.B, renamed, true);

        Assert.Equal("SampleB", AssemblyImage.Read(renamed).Name.Name);
    }

    [Fact]
    public void 读表_引用表元数据原样_含名单外的()
    {
        var refs = AssemblyImage.Read(Samples.A).Refs.Select(r => r.Name).ToList();

        // 读取引用表时不筛选依赖，业务库和运行时程序集都应保留。
        Assert.Contains("SampleB", refs);
        Assert.Contains("System.Runtime", refs);
    }

    [Fact]
    public void 读表_Mvid是编译器产物_非空()
    {
        // 模块版本标识来自文件中的模块声明。
        Assert.NotEqual(Guid.Empty, AssemblyImage.Read(Samples.A).Mvid);
    }

    [Fact]
    public void 读表_相对路径_报错()
    {
        var e = Assert.ThrowsAny<Exception>(() => AssemblyImage.Read("apps/SampleA.dll"));
        Assert.Contains("not absolute", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 目录不存在和文件不存在都会抛出 IOException 的子类。
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        Assert.ThrowsAny<IOException>(() => AssemblyImage.Read(missing));
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<BadImageFormatException>(() => AssemblyImage.Read(fake));
        Assert.Contains("invalid assembly", e.Message);
        Assert.Contains(fake, e.Message);
    }
}
