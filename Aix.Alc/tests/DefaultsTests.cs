using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Defaults.Taken: 名字归默认 ALC 一侧(已装进 Default 的 + TPA/框架目录解析的)就占用,
// 这些名字不许再进热更 ALC: 同名装两份, 同一个类型会变成两套, 跨界传参直接炸
public class DefaultsTests
{
    public DefaultsTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 占用_名字撞已装进默认ALC的()
    {
        // 来源一: 测试程序集自己就装在默认 ALC 里
        Assert.True(Defaults.Taken("Aix.Alc.Tests"));
        // 名单比较器全库 NoCase, 大小写变体也要认(默认比较器的坑钉死)
        Assert.True(Defaults.Taken("aix.alc.tests"));
    }

    [Fact]
    public void 占用_名字撞TPA里的框架件()
    {
        // 来源二: TPA(Trusted Platform Assemblies)/框架目录名单。
        // 挑件有讲究: System.Runtime/System.Linq 这类早被测试框架装进 Default, 撞的是
        // 来源一分不出来; 得挑本进程不会去用的框架件, 前置断言它确实没装,
        // Taken 为真就只能来自框架名单这条来源
        var name = "System.IO.Pipes.AccessControl";
        Assert.DoesNotContain(name, AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name));
        Assert.True(Defaults.Taken(name));
        // 同上: 框架名单并进来后也走 NoCase
        Assert.True(Defaults.Taken(name.ToLowerInvariant()));
    }

    [Fact]
    public void 不占用_两侧来源都不认识的名字()
    {
        Assert.False(Defaults.Taken("NoSuchAssemblyAnywhere"));
    }
}
