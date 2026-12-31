using Xunit;

namespace Aix.Alc.Tests;

// 验证受限共享在导出、创建使用者、公开和取消时均检查授权。
public sealed class SharingScopeTests
{
    private readonly Assemblies _files = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 关闭范围后不能通过登记入口直接追加新成员(bool publish)
    {
        using var scope = new SharingScope();
        if (publish) scope.Publish();
        else scope.Dispose();
        var id = ContextRegistry.NewIdentity("late");
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.Create(_files.Plan("SampleB"), id, false, scope));
        Assert.Null(ContextRegistry.GetInfo(id.Id));
    }

    [Fact]
    public async Task 创建中不能公开_取消后归还已取得的所有借用()
    {
        using var scope = new SharingScope();
        using var first = _files.CreateContext("first", "SampleB");
        using var second = _files.CreateContext("second", "SampleC");
        var plan = AssemblyPlan.FromFiles([], first.Export("SampleB"), second.Export("SampleC"));
        var creation = StartWhileLocked();
        await Assert.ThrowsAsync<InvalidOperationException>(() => creation);
        Assert.Equal(0, first.Snapshot().ActiveAccesses);
        Assert.Equal(0, second.Snapshot().ActiveAccesses);

        Task<AssemblyContext> StartWhileLocked()
        {
            // 暂停第二次借用。第一次已成功，说明创建确实已经进入范围。
            using var hold = second.LockState();
            var task = Task.Run(() => scope.CreateContext(plan, "cancelled"));
            Assert.True(SpinWait.SpinUntil(() => first.Snapshot().ActiveAccesses == 1, TimeSpan.FromSeconds(5)));
            Assert.Throws<InvalidOperationException>(scope.Publish);
            scope.Dispose();
            return task;
        }
    }

    [Fact]
    public void 未公开时只有同范围能借用_公开后原计划仍可创建使用者()
    {
        using var scope = new SharingScope();
        using var other = new SharingScope();
        using var provider = scope.CreateContext(_files.Plan("SampleB"), "provider");
        var export = scope.Export(provider, "SampleB");
        var plan = _files.Plan("SampleA", export);
        Assert.Throws<FileLoadException>(() => provider.Export("SampleB"));
        Assert.Throws<FileLoadException>(() => other.Export(provider, "SampleB"));
        Assert.Throws<FileLoadException>(() => ContextRegistry.Acquire(provider.Id));
        Assert.Throws<FileLoadException>(() => plan.CreateContext("ordinary"));
        Assert.Throws<FileLoadException>(() => other.CreateContext(plan, "wrong"));
        Assert.Throws<InvalidOperationException>(provider.AllowSharing);
        Assert.Equal(0, provider.Snapshot().ActiveAccesses);
        using var child = scope.CreateContext(plan, "same");
        var info = Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(child.Id));
        Assert.Empty(info.Assemblies);
        Assert.False(info.AllowsSharing);
        Assert.Contains(info.Planned, a => a.Name == "SampleA" && a.SourceId == child.Id);
        Assert.Contains(info.Planned, a => a.Name == "SampleB" && a.SourceId == provider.Id);
        Assert.Null(provider.Get("SampleB"));
        var loaded = child.Require("SampleB");
        Assert.Throws<FileLoadException>(() => AssemblyExport.FromLoaded(loaded));
        Assert.Throws<FileLoadException>(() => child.Export("SampleA"));
        scope.Publish();
        scope.Dispose();
        Assert.Throws<InvalidOperationException>(scope.Publish);
        Assert.True(provider.Snapshot().AllowsSharing);
        Assert.Throws<InvalidOperationException>(() => scope.CreateContext(plan, "late"));
        using var next = plan.CreateContext("now-public");
        Assert.Same(loaded, next.Require("SampleB"));
        Assert.Equal(provider.Id, AssemblyExport.FromLoaded(loaded).ContextId);
    }

    [Fact]
    public void 取消后不能新借用_已建立的借用可迟加载直至归还()
    {
        using var scope = new SharingScope();
        using var owner = scope.CreateContext(_files.Plan("SampleB"), "provider");
        var plan = _files.Plan("SampleA", scope.Export(owner, "SampleB"));
        using var user = scope.CreateContext(plan, "borrower");
        scope.Dispose();
        Assert.Throws<InvalidOperationException>(scope.Publish);
        Assert.Throws<FileLoadException>(() => ContextRegistry.Acquire(owner.Id, scope));
        Assert.Throws<FileLoadException>(() => plan.CreateContext("late"));
        owner.Dispose();
        Assert.Equal(ContextState.Retiring, owner.Info.State);
        Assert.Equal("SampleB", user.Require("SampleB").GetName().Name);
        user.Dispose();
        Assert.Equal(ContextState.Unloading, owner.Info.State);
    }

    [Fact]
    public void 多提供方部分借用失败_已取得的凭证全部归还()
    {
        using var left = new SharingScope();
        using var right = new SharingScope();
        using var first = left.CreateContext(_files.Plan("SampleB"), "first");
        using var second = right.CreateContext(_files.Plan("SampleC"), "second");
        var plan = AssemblyPlan.FromFiles([], left.Export(first, "SampleB"), right.Export(second, "SampleC"));
        Assert.Throws<FileLoadException>(() => left.CreateContext(plan, "partial"));
        Assert.Equal(0, first.Snapshot().ActiveAccesses);
        Assert.Equal(0, second.Snapshot().ActiveAccesses);
        right.Publish();
        using var child = left.CreateContext(plan, "both");
        Assert.Equal(2, child.Info.SharedIds.Count);
        Assert.Equal(1, first.Snapshot().ActiveAccesses);
        Assert.Equal(1, second.Snapshot().ActiveAccesses);
    }

    [Fact]
    public async Task 公开和取消并发只接受一种结果()
    {
        for (var i = 0; i < 20; i++)
        {
            using var scope = new SharingScope();
            using var provider = scope.CreateContext(_files.Plan("SampleB"), "race");
            var publish = Task.Run(() => Record.Exception(scope.Publish));
            await Task.WhenAll(publish, Task.Run(scope.Dispose));
            if (await publish is null)
                Assert.Equal(provider.Id, provider.Export("SampleB").ContextId);
            else
            {
                Assert.IsType<InvalidOperationException>(await publish);
                Assert.Throws<FileLoadException>(() => provider.Export("SampleB"));
            }
        }
    }
}
