using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证临时环境转为共享环境时的实例身份、访问凭证和并发约束。
public sealed class MakeSharedTests
{
    [Fact]
    public void 原地转共享_保留编号和实例_借用结束才卸载()
    {
        using var context = ContextRegistry.CreateTemporary("server", AssemblyPlan.FromFiles([Samples.B]));
        var assembly = context.Require("SampleB");
        var loader = AssemblyLoadContext.GetLoadContext(assembly);
        var id = context.Id;
        Assert.Equal(ContextKind.Temporary, context.Kind);
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], assembly));

        ContextRegistry.MakeShared(assembly);
        ContextRegistry.MakeShared(assembly);
        var info = Assert.Single(ContextRegistry.List(), item => item.Id == id);
        Assert.Equal(ContextKind.Shared, info.Kind);
        Assert.Equal(ContextState.Active, info.State);
        Assert.Equal(1, info.Generation);
        Assert.Equal("server", info.Owner);
        Assert.Same(assembly, context.Require("SampleB"));
        Assert.Same(loader, context.LoadContext);

        using var child = ContextRegistry.CreateService("first", 1, 1, AssemblyPlan.FromFiles([], assembly));
        Assert.Equal(id, child.Info.SharedId);
        context.Dispose();
        Assert.Equal(ContextState.Retiring, context.Info.State);
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.MakeShared(assembly));
        Assert.Same(assembly, child.LoadFromAssemblyName(assembly.GetName()));
        child.Dispose();
        Assert.Equal(ContextState.Unloading, context.Info.State);
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.MakeShared(assembly));
        GC.KeepAlive(loader);
    }

    [Fact]
    public void 动作执行期间转共享再换代_保留原有访问凭证和上游来源()
    {
        using var source = ContextRegistry.CreateShared("source", AssemblyPlan.FromFiles([Samples.B]));
        var dependency = source.Require("SampleB");
        var plan = AssemblyPlan.FromFiles([Samples.A], dependency);
        using var context = ContextRegistry.CreateTemporary("command", plan);
        using var access = ContextRegistry.Acquire(context.Id);
        var entry = context.Require("SampleA");
        ContextRegistry.MakeShared(entry);
        Assert.Equal(source.Id, context.Info.SharedId);
        using var candidate = ContextRegistry.CreateSharedCandidate(context.Id, AssemblyPlan.FromFiles([Samples.C]), 2);
        ContextRegistry.PromoteShared(candidate.Id);
        source.Dispose();
        Assert.Equal(ContextState.Retiring, source.Info.State);
        Assert.Equal(ContextState.Retiring, context.Info.State);
        Assert.Same(entry, access.Get("SampleA"));
        Assert.Same(dependency, context.LoadContext.LoadFromAssemblyName(dependency.GetName()));
        access.Dispose();
        Assert.Equal(ContextState.Unloading, context.Info.State);
        Assert.Equal(ContextState.Unloading, source.Info.State);
    }

    [Fact]
    public void 已有共享环境_不重置代次_不接受候选或服务环境()
    {
        ContextRegistry.MakeShared(typeof(ContextRegistry).Assembly);
        var plan = AssemblyPlan.FromFiles([Samples.B]);
        using var current = ContextRegistry.CreateShared("current", plan, 3);
        ContextRegistry.MakeShared(current.Require("SampleB"));
        Assert.Equal(3, current.Info.Generation);
        using var candidate = ContextRegistry.CreateSharedCandidate(current.Id, plan, 4);
        var next = candidate.Require("SampleB");
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.MakeShared(next));
        Assert.Equal(ContextState.Candidate, candidate.Info.State);
        using var service = ContextRegistry.CreateService("private", 9, 1, plan);
        var own = service.Require("SampleB");
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.MakeShared(own));
        Assert.Equal(ContextKind.Service, service.Kind);
    }

    [Fact]
    public async Task 并发转换同一所有者_只有一个成功_之后可以按正常流程换代()
    {
        var plan = AssemblyPlan.FromFiles([Samples.B]);
        using var one = ContextRegistry.CreateTemporary("race", plan);
        using var two = ContextRegistry.CreateTemporary("race", plan);
        var first = one.Require("SampleB");
        var second = two.Require("SampleB");
        using var barrier = new Barrier(2);
        var results = await Task.WhenAll(new[] { first, second }.Select(assembly => Task.Run(() =>
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return Record.Exception(() => ContextRegistry.MakeShared(assembly));
        })));
        var error = Assert.IsType<InvalidOperationException>(Assert.Single(results, result => result is not null));
        Assert.Equal("Shared context already registered: race", error.Message);
        var active = results[0] is null ? one : two;
        var other = active == one ? two : one;
        Assert.Equal(ContextKind.Shared, active.Kind);
        Assert.Equal(ContextKind.Temporary, other.Kind);
        Assert.Equal(0, other.Info.Generation);
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.CreateShared("race", plan));
        using var candidate = ContextRegistry.CreateSharedCandidate(active.Id, plan, 2);
        ContextRegistry.PromoteShared(candidate.Id);
        Assert.Equal(ContextState.Active, candidate.Info.State);
        Assert.Equal(ContextState.Unloading, active.Info.State);
    }
}
