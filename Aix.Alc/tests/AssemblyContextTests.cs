using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 验证装载环境只使用计划选定的程序集和共享来源。
public class AssemblyContextTests
{
    public AssemblyContextTests()
    {
        Samples.RequireAll();
    }

    // 调用 SampleA 的 UseBeta，触发对 SampleB 的首次解析。
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 路由_计划内依赖_首次使用时装到同一上下文()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var context = assemblies.CreateContext(nameof(AssemblyContextTests), "SampleA");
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
    public void 保留计划_只保留选中的元数据_不保留整张快照()
    {
        var (plan, registry, dependency, unused) = SelectEntry();
        GC.Collect();
        Assert.False(registry.IsAlive);
        Assert.False(unused.IsAlive);
        Assert.True(dependency.IsAlive);
        using var context = ContextRegistry.CreateTemporary("entry", plan);
        Assert.Equal("alpha-beta", InvokeUseBeta(context.Require("SampleA")));
    }

    // 创建 SampleA 的装载计划，用弱引用观察原集合、必要依赖和无关文件能否回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (AssemblyPlan, WeakReference, WeakReference, WeakReference) SelectEntry()
    {
        var snapshot = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!, Path.GetDirectoryName(Samples.C)!]);
        var plan = AssemblyPlan.FromSnapshot(snapshot, [Samples.A]);
        return (plan, new(snapshot), new(snapshot.Get("SampleB")!), new(snapshot.Get("SampleC")!));
    }

    [Fact]
    public void 显式装载_不返回原始加载器缓存的另一版或未声明的程序集()
    {
        using var context = ContextRegistry.CreateTemporary("cache", AssemblyPlan.FromFiles([Samples.B, Samples.C]));
        var loader = AssemblyLoadContext.GetLoadContext(context.Require("SampleB"))!;
        var other = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.Cv2));
        Assert.Equal(AssemblyName.GetAssemblyName(Samples.C).FullName, other.FullName);
        Assert.NotEqual(Metadata.Read(Samples.C).Guid, other.ManifestModule.ModuleVersionId);
        Assert.Throws<FileLoadException>(() => context.Require("SampleC"));
        Assert.Throws<FileLoadException>(() => context.RequireFile(Samples.C));
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(new AssemblyName("SampleC")));

        var undeclared = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.A));
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(undeclared.GetName()));
    }

    [Fact]
    public void 显式装载_同一份共享文件装入私有环境也不能代替计划来源()
    {
        using var source = ContextRegistry.CreateShared("cache-source", AssemblyPlan.FromFiles([Samples.C]));
        var shared = source.Require("SampleC");
        using var context = ContextRegistry.CreateTemporary("cache-child", AssemblyPlan.FromFiles([Samples.B], shared));
        var loader = AssemblyLoadContext.GetLoadContext(context.Require("SampleB"))!;
        var copy = loader.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
        Assert.Equal(shared.ManifestModule.ModuleVersionId, copy.ManifestModule.ModuleVersionId);
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(shared.GetName()));
    }

    [Fact]
    public void 共享根_文件删除后按快照核对编译产物_拒绝同名另一版()
    {
        var dir = Directory.CreateTempSubdirectory("shared-root-");
        try
        {
            var file = Path.Combine(dir.FullName, "SampleC.dll");
            File.Copy(Samples.C, file);
            var assemblies = Assemblies.Scan([dir.FullName]);
            File.Delete(file);

            using var source = ContextRegistry.CreateShared("source", AssemblyPlan.FromSnapshot(assemblies, [file]));
            var shared = source.RequireFile(file);
            var plan = AssemblyPlan.FromSnapshot(assemblies, [file], shared);
            Assert.False(plan.IsPrivate("SampleC"));
            using var child = ContextRegistry.CreateTemporary("child", plan);
            Assert.Same(shared, child.LoadFromAssemblyName(shared.GetName()));

            using var other = ContextRegistry.CreateShared("other", AssemblyPlan.FromFiles([Samples.Cv2]));
            var replacement = other.Require("SampleC");
            Assert.Equal(shared.FullName, replacement.FullName);
            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromSnapshot(assemblies, [file], replacement));
        }
        finally { dir.Delete(true); }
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
        // 即使集合中有平台程序集，也必须由运行时检查请求的版本。
        var registry = Assemblies.FromFiles([Defaults.FrameworkFile("System.Net.Ping")!, Samples.C]);
        var plan = AssemblyPlan.FromSnapshot(registry, [Samples.C]);
        using var context = ContextRegistry.CreateTemporary(nameof(AssemblyContextTests), plan);

        Assert.Throws<FileNotFoundException>(() =>
            context.LoadFromAssemblyName(new AssemblyName("System.Net.Ping, Version=99.0.0.0")));
        var asm = context.LoadFromAssemblyName(new AssemblyName("System.Net.Ping"));
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
        Assert.Null(context.Get("System.Net.Ping"));
    }
}
