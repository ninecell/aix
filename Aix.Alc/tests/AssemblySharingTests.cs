using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证共享只针对明确指定的程序集和来源，不改变环境的用途或释放责任。
public sealed class AssemblySharingTests
{
    [Fact]
    public void 同名环境各自装载_私有程序集不能冒充默认来源()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var first = assemblies.CreateContext(contextName: "mail", assemblyName: "SampleA");
        using var second = assemblies.CreateContext("mail", "SampleA");
        Assert.Equal("mail", first.Name);
        Assert.Equal(first.Name, second.Name);
        Assert.NotEqual(first.Id, second.Id);
        var dependency = first.Require("SampleB");
        Assert.NotSame(dependency, second.Require("SampleB"));
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromDefault(dependency));
        Assert.Throws<ArgumentException>(() => assemblies.CreateContext(" ", "SampleA"));
    }

    [Fact]
    public void 指定一个契约不开放同环境的其他程序集_拒绝同名不同来源()
    {
        var plan = AssemblyPlan.FromFiles([Samples.B, Samples.C]);
        using var first = plan.CreateContext("first");
        using var second = plan.CreateContext("second");
        var contract = first.Require("SampleB");
        var other = first.Require("SampleC");
        var foreign = second.Export("SampleB");
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], first.Export("SampleB"), foreign));
        using var child = AssemblyPlan.FromFiles([], first.Export("SampleB")).CreateContext("child");
        Assert.Same(contract, child.Require("SampleB"));
        Assert.Throws<FileLoadException>(() => child.Require("SampleC"));
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromDefault(other));
        Assert.Equal(first.Id, child.Info.SharedId);
    }

    [Fact]
    public void 未登记的加载器和绕过装载计划的程序集不能提供契约()
    {
        var external = new AssemblyLoadContext("external", isCollectible: true);
        try
        {
            var foreign = external.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
            Assert.Throws<FileLoadException>(() => AssemblyExport.FromDefault(foreign));
        }
        finally { external.Unload(); }

        using var source = AssemblyPlan.FromFiles([Samples.B]).CreateContext("source");
        var injected = source.LoadContext.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromLoaded(injected));

        // 即使文件完全相同，绕过计划预先装入的实例也不能作为契约来源。
        var bypass = source.LoadContext.LoadFromAssemblyPath(Path.GetFullPath(Samples.B));
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromLoaded(bypass));
    }

    [Fact]
    public void 多层借用按实际来源延迟卸载_最后一个借用结束后逐级释放()
    {
        using var source = AssemblyPlan.FromFiles([Samples.B]).CreateContext("source");
        var b = source.Require("SampleB");
        using var middle = AssemblyPlan.FromFiles([Samples.A], source.Export("SampleB")).CreateContext("middle");
        var a = middle.Require("SampleA");
        var plan = AssemblyPlan.FromFiles([], middle.Export("SampleA"));
        using var last = plan.CreateContext("last");
        source.Dispose();
        middle.Dispose();
        Assert.Equal(ContextState.Retiring, source.Info.State);
        Assert.Equal(ContextState.Retiring, middle.Info.State);
        Assert.Throws<ObjectDisposedException>(() => plan.CreateContext("late"));
        Assert.Throws<ObjectDisposedException>(() => middle.Export("SampleA"));
        Assert.Same(a, last.Require("SampleA"));
        Assert.Same(b, middle.LoadContext.LoadFromAssemblyName(b.GetName()));
        last.Dispose();
        Assert.Equal(ContextState.Unloading, middle.Info.State);
        Assert.Equal(ContextState.Unloading, source.Info.State);
    }
}
