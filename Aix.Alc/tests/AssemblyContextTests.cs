using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

public class AssemblyContextTests : IDisposable
{
    public AssemblyContextTests()
    {
        Samples.RequireAll();
        Metadata.Clear();
    }

    public void Dispose() => Metadata.Clear();

    // SampleA.Alpha.UseBeta 首次执行时才会解析 SampleB。
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 路由_计划内依赖_首次使用时装到同一上下文()
    {
        Metadata.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var context = ContextRegistry.CreateTemporary(nameof(AssemblyContextTests), Samples.A);
        // 从运行时按名解析的入口装载，和按文件 Require 走不同的入口。
        var asmA = context.LoadFromAssemblyName(new AssemblyName("SampleA"));
        Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmA));
        Assert.Null(context.Get("SampleB"));

        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
        var asmB = context.Get("SampleB");
        Assert.NotNull(asmB);
        Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmB));
        Assert.Same(asmB, context.LoadFromAssemblyName(new AssemblyName("SampleB")));
    }

    [Fact]
    public void 显式装载_不返回原始加载器缓存的另一版或未声明的程序集()
    {
        using var context = ContextRegistry.CreateTemporary("cache", AssemblyPlan.FromFiles([Samples.B, Samples.C]));
        var loader = AssemblyLoadContext.GetLoadContext(context.Require(Samples.B))!;
        var other = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.Cv2));
        Assert.Equal(AssemblyName.GetAssemblyName(Samples.C).FullName, other.FullName);
        Assert.NotEqual(Metadata.Read(Samples.C, false).Guid, other.ManifestModule.ModuleVersionId);
        Assert.Throws<FileLoadException>(() => context.Require(Samples.C));
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(new AssemblyName("SampleC")));

        var undeclared = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.A));
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(undeclared.GetName()));
    }

    [Fact]
    public void 显式装载_同一份共享文件装入私有环境也不能代替计划来源()
    {
        using var source = ContextRegistry.CreateShared("cache-source", AssemblyPlan.FromFiles([Samples.C]));
        var shared = source.Require(Samples.C);
        using var context = ContextRegistry.CreateTemporary("cache-child", AssemblyPlan.FromFiles([Samples.B], shared));
        var loader = AssemblyLoadContext.GetLoadContext(context.Require(Samples.B))!;
        var copy = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
        Assert.Equal(shared.ManifestModule.ModuleVersionId, copy.ManifestModule.ModuleVersionId);
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(shared.GetName()));
    }

    [Fact]
    public void 路由_独立计划缺少依赖_创建时拒绝()
    {
        var e = Assert.Throws<FileLoadException>(() =>
        {
            var plan = AssemblyPlan.FromFiles([Samples.A]);
            using var context = ContextRegistry.CreateTemporary(nameof(AssemblyContextTests), plan);
        });
        Assert.Contains("SampleB", e.Message);
    }

    [Fact]
    public void 路由_名字在TPA清单里的_不查名册直接交默认ALC_版本由它核()
    {
        // 名册里登记了平台文件也不能按路径装载，否则会绕过运行时的版本检查。
        Metadata.Read(Defaults.FrameworkFile("System.Net.Ping")!);
        Metadata.Read(Samples.C);
        using var context = ContextRegistry.CreateTemporary(nameof(AssemblyContextTests), Samples.C);

        Assert.Throws<FileNotFoundException>(() =>
            context.LoadFromAssemblyName(new AssemblyName("System.Net.Ping, Version=99.0.0.0")));
        var asm = context.LoadFromAssemblyName(new AssemblyName("System.Net.Ping"));
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
        Assert.Null(context.Get("System.Net.Ping"));
    }
}
