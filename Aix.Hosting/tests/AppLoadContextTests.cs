using System.Reflection;
using Xunit;

using System.Runtime.Loader;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// AppLoadContext(下文简称 ALC): 一个模块的组内路由
public class AppLoadContextTests
{
    public AppLoadContextTests()
    {
        Samples.RequireAll();
    }

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发 Load 路由的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 路由_组员都装了_A用B不出这个ALC()
    {
        var alc = new AppLoadContext(["SampleA", "SampleB"]);
        var asmA = alc.LoadFromAssemblyPath(Samples.A);
        var asmB = alc.LoadFromAssemblyPath(Samples.B);

        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
        // 两个程序集都住在这一个 ALC 里
        Assert.Same(alc, AssemblyLoadContext.GetLoadContext(asmA));
        Assert.Same(alc, AssemblyLoadContext.GetLoadContext(asmB));
        // 这个 ALC 里最终就这两个, 没有第三个被顺带拉进来
        Assert.Equal(2, alc.Assemblies.Count());
    }

    [Fact]
    public void 路由_组员没装_以装载失败告终()
    {
        // 组里声明了 SampleB 却没装载, 用到时必须报错, 不能悄悄混过去。
        // Load 里抛的错经运行时转手长成 FileLoadException; 组外的(见下一条)才是 FileNotFoundException
        var alc = new AppLoadContext(["SampleA", "SampleB"]);
        var asmA = alc.LoadFromAssemblyPath(Samples.A);

        var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
        Assert.IsType<FileLoadException>(e.InnerException);
        Assert.Contains("SampleB", e.InnerException.Message);
    }

    [Fact]
    public void 路由_组外的交默认ALC去解析()
    {
        // 先清场:别的测试可能把 SampleB 登记成了 libs,这里要的就是它不在
        LibAssemblies.Clear();

        // 组里只有 SampleA: SampleB 属于组外, 路由返回 null 交给默认 ALC;
        // 测试进程的默认 ALC 也解析不到 SampleB(样例不进依赖清单), 所以以找不到告终
        var alc = new AppLoadContext(["SampleA"]);
        var asmA = alc.LoadFromAssemblyPath(Samples.A);

        var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
        Assert.IsType<FileNotFoundException>(e.InnerException);
        Assert.Contains("SampleB", e.InnerException.Message);
    }

    [Fact]
    public void 路由_组外在libs登记的_用libs那份不重装()
    {
        // SampleB 按 libs 装进另一个 ALC 并登记; SampleA 组外解析 SampleB 应拿到这份, 不装第二份
        var libAlc = new AppLoadContext(["SampleB"]);
        var asmB = libAlc.LoadFromAssemblyPath(Samples.B);
        LibAssemblies.Register(asmB);
        try
        {
            var alc = new AppLoadContext(["SampleA"]);
            var asmA = alc.LoadFromAssemblyPath(Samples.A);

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            // 业务 ALC 里只有 SampleA 自己: SampleB 没被重装, 用的是 libs 那份
            Assert.Single(alc.Assemblies);
        }
        finally
        {
            LibAssemblies.Clear();
        }
    }
}
