using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Annos;
using Xunit;

namespace Aix.Alc.Tests;

// Metadata.Read: 只读元数据不加载。名字/Mvid/引用表都取自程序集内部, 与文件名无关。
// 这里只测读取, 一律不登记(cache: false), 不碰进程级名册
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

        Assert.Equal("SampleB", Metadata.Read(renamed, false).Name.Name);
    }

    [Fact]
    public void 读表_引用表元数据原样_含名单外的()
    {
        var refs = Metadata.Read(Samples.A, false).Refs.Select(r => r.Name).ToList();

        // 名册内的依赖 + 框架件都在, 原样不过滤: 哪些算名册里的, 由使用方对着名册判断
        Assert.Contains("SampleB", refs);
        Assert.Contains("System.Runtime", refs);
    }

    [Fact]
    public void 读表_Mvid是编译器产物_非空()
    {
        // Module Version Id: 每次编译现生成, 同名同版本的不同编译产物也能分辨
        Assert.NotEqual(Guid.Empty, Metadata.Read(Samples.A, false).Guid);
    }

    [Fact]
    public void 读表_程序集没标Reloadable_默认可热更()
    {
        Assert.True(Metadata.Read(Samples.B, false).Reloadable);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 读表_程序集标了Reloadable_按标注取值(bool reloadable)
    {
        var ctor = typeof(ReloadableAttribute).GetConstructor([typeof(bool)]);
        var tips = typeof(ReloadableAttribute).GetProperty(nameof(ReloadableAttribute.Tips));
        Assert.NotNull(ctor);
        Assert.NotNull(tips);

        var builder = new PersistedAssemblyBuilder(new AssemblyName("SampleReloadable"), typeof(object).Assembly);
        builder.DefineDynamicModule("SampleReloadable");
        builder.SetCustomAttribute(new CustomAttributeBuilder(ctor, [reloadable], [tips], ["test"]));

        var file = Path.Combine(TempDir.Create(), $"{Guid.NewGuid():N}.dll");
        try
        {
            builder.Save(file);
            Assert.Equal(reloadable, Metadata.Read(file, false).Reloadable);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void 读表_相对路径_报错()
    {
        var e = Assert.ThrowsAny<Exception>(() => Metadata.Read("apps/SampleA.dll", false));
        Assert.Contains("not absolute", e.Message);
    }

    [Fact]
    public void 读表_文件不存在_报错()
    {
        // 用系统临时目录拼不存在的全路径, 不写死盘符。打不开的文件原生异常直穿
        //(目录缺失/文件缺失都在 IOException 家族), 由扫描侧统一收口成问题文字
        var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
        Assert.ThrowsAny<IOException>(() => Metadata.Read(missing, false));
    }

    [Fact]
    public void 读表_不是dll的文件_报错()
    {
        var fake = Path.Combine(TempDir.Create(), "Fake.dll");
        File.WriteAllText(fake, "this is not a dll");

        var e = Assert.Throws<BadImageFormatException>(() => Metadata.Read(fake, false));
        Assert.Contains("invalid assembly", e.Message);
        Assert.Contains(fake, e.Message);
    }
}
