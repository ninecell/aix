using System.Reflection;
using System.Runtime.Loader;
using Aix.Hosting.Assemblies;
using Xunit;

namespace Aix.Hosting.Tests;

// AppAssemblyContext: 一个 dll 一个 ALC, 依赖解析查 AddRef 注册进来的实例
public class AppAssemblyContextTests
{
    public AppAssemblyContextTests()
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
    public void 路由_AddRef里有的_用注册那份不重装()
    {
        // SampleB 先装进它自己的 ALC; SampleA 的 ALC 用 AddRef 注册这份实例,
        // 解析 SampleB 时拿到的是它, 不装第二份
        var libAlc = new AppAssemblyContext(Meta.Read(Samples.B));
        var asmB = libAlc.LoadFromAssemblyPath(Samples.B);

        var alc = new AppAssemblyContext(Meta.Read(Samples.A));
        alc.AddRef("SampleB", asmB);
        var asmA = alc.LoadFromAssemblyPath(Samples.A);

        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
        // 业务 ALC 里只有 SampleA 自己: SampleB 没被重装, 还是 libs ALC 里那份
        Assert.Single(alc.Assemblies);
        Assert.Same(libAlc, AssemblyLoadContext.GetLoadContext(asmB));
    }

    [Fact]
    public void 路由_AddRef里没有的_交默认ALC去解析()
    {
        // 没注册 SampleB: 路由返回 null 交给默认 ALC;
        // 测试进程的默认 ALC 也解析不到 SampleB(样例不进依赖清单), 以找不到告终
        var alc = new AppAssemblyContext(Meta.Read(Samples.A));
        var asmA = alc.LoadFromAssemblyPath(Samples.A);

        var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
        Assert.IsType<FileNotFoundException>(e.InnerException);
        Assert.Contains("SampleB", e.InnerException.Message);
    }
}
