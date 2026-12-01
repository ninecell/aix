using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// AssemblyContext: 一个 dll 一个 ALC, 依赖解析经 Load 回调懒路由(查名册, 没有交默认 ALC)
public class AssemblyContextTests
{
    public AssemblyContextTests()
    {
        Samples.RequireAll();
    }

    private static string DirA => Path.GetDirectoryName(Samples.A)!;

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发 Load 路由的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 路由_名册里有的_经Require进它自己的ALC()
    {
        // 与 LoadTests 的分野: 那边走 Require 正门装根, 这里直接造 ALC 装载,
        // 钉的是 Load 回调这条懒路由口——首次调用到 B 的代码时经名册把 B 带进来, 不装第二份
        Assemblies.Clear();
        try
        {
            Metadata.Scan([DirA]);
            var alc = new AssemblyContext(Metadata.GetMeta("SampleA")!);
            var asmA = alc.LoadFromAssemblyPath(Samples.A);

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

            // 业务 ALC 里只有 SampleA 自己: SampleB 没被重装, Load 回调给它另起了自己的 ALC
            Assert.Single(alc.Assemblies);
            var asmB = Assemblies.Get("SampleB");
            var alcB = AssemblyLoadContext.GetLoadContext(asmB!)!;
            Assert.NotSame(alc, alcB);
            Assert.True(alcB.IsCollectible);
            Assert.Single(alcB.Assemblies);
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 路由_名册里没有的_交默认ALC去解析()
    {
        // 名册里没有 SampleB(不扫不装, SampleA 的元数据也只读不登记): Load 返回 null 交给默认 ALC;
        // 测试进程的默认 ALC 也解析不到 SampleB(样例不进依赖清单), 以找不到告终
        Assemblies.Clear();
        try
        {
            var alc = new AssemblyContext(Metadata.Read(Samples.A, false));
            var asmA = alc.LoadFromAssemblyPath(Samples.A);

            var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
            Assert.IsType<FileNotFoundException>(e.InnerException);
            Assert.Contains("SampleB", e.InnerException!.Message);
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 路由_名字在TPA清单里的_不查名册直接交默认ALC_版本由它核()
    {
        // 名字在 TPA 清单里的, Load 回调不查名册, 直接交给默认 ALC 按名字解析, 版本够不够由运行时判。
        // 名册里登记了 TPA 那个文件也一样: 经名册按路径装回来的程序集运行时不再核版本, 要 99 版也会拿回 10 版
        Assemblies.Clear();
        try
        {
            Metadata.Read(Defaults.FrameworkFile("System.Net.Ping")!);
            var alc = new AssemblyContext(Metadata.Read(Samples.C, false));

            Assert.Throws<FileNotFoundException>(() =>
                alc.LoadFromAssemblyName(new AssemblyName("System.Net.Ping, Version=99.0.0.0")));
            // 版本够的照常拿到默认 ALC 里 TPA 那份
            var asm = alc.LoadFromAssemblyName(new AssemblyName("System.Net.Ping"));
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
        }
        finally
        {
            Assemblies.Clear();
        }
    }
}
