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
    public void 路由_名册里有现役份_解析拿到它不重装()
    {
        // 与 LoadTests 的分野: 那边走 Require 正门装根, 这里直接造 ALC 装载,
        // 钉的是 Load 回调这条懒路由口——首次调用到 B 的代码时经名册把 B 带进来, 不装第二份
        Registry.Clear();
        try
        {
            Assemblies.Scan(DirA);
            var alc = new AssemblyContext(Registry.GetMeta("SampleA")!);
            var asmA = alc.LoadFromAssemblyPath(Samples.A);

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

            // 业务 ALC 里只有 SampleA 自己: SampleB 没被重装, Load 回调给它另起了自己的 ALC
            Assert.Single(alc.Assemblies);
            var asmB = Registry.GetAssembly("SampleB");
            var alcB = AssemblyLoadContext.GetLoadContext(asmB!)!;
            Assert.NotSame(alc, alcB);
            Assert.True(alcB.IsCollectible);
            Assert.Single(alcB.Assemblies);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 路由_名册里没有的_交默认ALC去解析()
    {
        // 名册里没有 SampleB(不扫不装): Load 返回 null 交给默认 ALC;
        // 测试进程的默认 ALC 也解析不到 SampleB(样例不进依赖清单), 以找不到告终
        Registry.Clear();
        try
        {
            var alc = new AssemblyContext(Metadata.Read(Samples.A));
            var asmA = alc.LoadFromAssemblyPath(Samples.A);

            var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
            Assert.IsType<FileNotFoundException>(e.InnerException);
            Assert.Contains("SampleB", e.InnerException!.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }
}
