using Xunit;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// DefaultAssemblies.Reject: 名单里出现默认 ALC(AssemblyLoadContext) 一侧的名字就报错
public class DefaultAssembliesTests
{
    public DefaultAssembliesTests()
    {
        Samples.RequireAll();
    }

    // 造一个条目, 只有名字参与判断
    private static AssemblyInfo Item(string name)
    {
        return new AssemblyInfo(name, $"D:/apps/{name}.dll", []);
    }

    [Fact]
    public void 拒收_名字撞已装进默认ALC的()
    {
        // 测试程序集自己就装在默认 ALC 里(它同时也进了部署清单, 那条来源单独有测试钉)
        var e = Assert.ThrowsAny<Exception>(() =>
            DefaultAssemblies.Reject([Item("Aix.Hosting.Tests")]));
        Assert.Contains("already taken", e.Message);
    }

    [Fact]
    public void 拒收_名字撞测试目录下的dll()
    {
        // 得现拷一个"不在依赖清单里"的 dll 进测试目录, 才钉得住"目录扫描"这条来源:
        // 现成的 xunit.core 也在依赖清单里, 拿它测不出这条来源干没干活。
        // TPA 是进程启动时定死的, 后拷的文件只影响扫描, 试完删掉
        var copy = Path.Combine(AppContext.BaseDirectory, "SampleC.dll");
        File.Copy(Samples.C, copy);
        try
        {
            var e = Assert.ThrowsAny<Exception>(() =>
                DefaultAssemblies.Reject([Item("SampleC")]));
            Assert.Contains("already taken", e.Message);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    [Fact]
    public void 拒收_名字撞框架自带的()
    {
        // TPA(Trusted Platform Assemblies, 部署清单解析出的名单) 是进程级数据,
        // 塞个假名单进去试, 试完还原
        const string key = "TRUSTED_PLATFORM_ASSEMBLIES";
        var old = AppContext.GetData(key);
        try
        {
            AppContext.SetData(key, "/usr/framework/System.NotExistsAnywhere.dll");
            var e = Assert.Throws<Exception>(() =>
                DefaultAssemblies.Reject([Item("System.NotExistsAnywhere")]));
            Assert.Contains("already taken", e.Message);
        }
        finally
        {
            AppContext.SetData(key, old);
        }
    }

    [Fact]
    public void 通过_三个来源都不认识的名字()
    {
        // 不抛就是通过
        DefaultAssemblies.Reject([Item("NoSuchAssemblyAnywhere")]);
    }
}
