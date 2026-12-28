using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证共享只针对明确指定的程序集和来源，不改变环境的用途或释放责任。
public sealed class AssemblySharingTests
{
    [Fact]
    public void 同名环境各自装载_公开入口不能借用其他环境的私有程序集()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var first = assemblies.CreateContext(contextName: "mail", assemblyName: "SampleA");
        using var second = assemblies.CreateContext("mail", "SampleA");
        Assert.Equal("mail", first.Name);
        Assert.Equal(first.Name, second.Name);
        Assert.NotEqual(first.Id, second.Id);
        var dependency = first.Require("SampleB");
        Assert.NotSame(dependency, second.Require("SampleB"));
        Assert.Throws<FileLoadException>(() => assemblies.CreateContext("other", "SampleA", dependency));
        Assert.Throws<ArgumentException>(() => assemblies.CreateContext(" ", "SampleA"));
    }

    [Fact]
    public void 指定一个契约不开放同环境的其他程序集_也不允许夹带别处的程序集()
    {
        var plan = AssemblyPlan.FromFiles([Samples.B, Samples.C]);
        using var first = plan.CreateContext("first");
        using var second = plan.CreateContext("second");
        var contract = first.Require("SampleB");
        var other = first.Require("SampleC");
        var foreign = second.Require("SampleC");
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], [contract, foreign], provider: contract));
        using var child = AssemblyPlan.FromFiles([], [contract], provider: contract).CreateContext("child");
        Assert.Same(contract, child.Require("SampleB"));
        Assert.Throws<FileLoadException>(() => child.Require("SampleC"));
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], other));
        Assert.Equal(first.Id, child.Info.SharedId);
        Assert.Equal(0, first.Info.Generation);
    }

    [Fact]
    public void 未登记的加载器和绕过装载计划的程序集不能提供契约()
    {
        var external = new AssemblyLoadContext("external", isCollectible: true);
        try
        {
            var foreign = external.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], [foreign], provider: foreign));
        }
        finally { external.Unload(); }

        using var source = AssemblyPlan.FromFiles([Samples.B]).CreateContext("source");
        var injected = source.LoadContext.LoadFromAssemblyPath(Path.GetFullPath(Samples.C));
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], [injected], provider: injected));

        // 即使文件完全相同，绕过计划预先装入的实例也不能作为契约来源。
        var bypass = source.LoadContext.LoadFromAssemblyPath(Path.GetFullPath(Samples.B));
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], [bypass], provider: bypass));
    }

    [Fact]
    public void 多层借用按实际来源延迟卸载_最后一个借用结束后逐级释放()
    {
        using var source = AssemblyPlan.FromFiles([Samples.B]).CreateContext("source");
        var b = source.Require("SampleB");
        using var middle = AssemblyPlan.FromFiles([Samples.A], [b], provider: b).CreateContext("middle");
        var a = middle.Require("SampleA");
        var plan = AssemblyPlan.FromFiles([], [a], provider: a);
        using var last = plan.CreateContext("last");
        source.Dispose();
        middle.Dispose();
        Assert.Equal(ContextState.Retiring, source.Info.State);
        Assert.Equal(ContextState.Retiring, middle.Info.State);
        Assert.Throws<ObjectDisposedException>(() => plan.CreateContext("late"));
        Assert.Throws<ObjectDisposedException>(() => AssemblyPlan.FromFiles([], [a], provider: a));
        Assert.Same(a, last.Require("SampleA"));
        Assert.Same(b, middle.LoadContext.LoadFromAssemblyName(b.GetName()));
        last.Dispose();
        Assert.Equal(ContextState.Unloading, middle.Info.State);
        Assert.Equal(ContextState.Unloading, source.Info.State);
    }

    [Fact]
    public async Task 同一现役环境的两个候选并发提交_只有一个能接替()
    {
        var plan = AssemblyPlan.FromFiles([Samples.C]);
        using var original = plan.CreateContext("same", 7, 1);
        using var unrelated = plan.CreateContext("same", 8, 1);
        using var left = plan.CreateCandidate(original, 2);
        using var right = plan.CreateCandidate(original, 3);
        Assert.Throws<InvalidOperationException>(() => plan.CreateCandidate(original, 1));
        Assert.Throws<InvalidOperationException>(() => left.Replace(unrelated));
        var errors = await Task.WhenAll(new[] { left, right }.Select(candidate =>
            Task.Run(() => Record.Exception(() => candidate.Replace(original)))));
        Assert.IsType<InvalidOperationException>(Assert.Single(errors, e => e is not null));
        var current = errors[0] is null ? left : right;
        Assert.Equal(ContextState.Active, current.Info.State);
        Assert.Equal(original.Info.InstanceId, current.Info.InstanceId);
        Assert.Equal(original.Id, current.Info.ReplacesId);
        Assert.Equal(ContextState.Retiring, original.Info.State);
        Assert.Throws<ObjectDisposedException>(() => original.Require("SampleC"));
        original.Dispose();
        Assert.Equal(ContextState.Unloading, original.Info.State);
        Assert.Equal(ContextState.Active, unrelated.Info.State);
    }
}
