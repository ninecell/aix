using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证装载环境停止使用后的卸载、失败重试和回收状态。
public sealed class RetirementTests
{
    [Fact]
    public void 卸载回调可以首次解析私有依赖_不能重新借用_回调结束后可回收()
    {
        var (id, references) = LoadDuringUnload();
        Assert.Contains(Info(id).Assemblies, a => a.Name == "SampleB" && a.SourceId == id);
        AssertCollected(id, references);
    }

    // 在卸载回调中首次调用 SampleB，验证此时仍能解析依赖，但不能新增借用。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Id, WeakReference[] References) LoadDuringUnload()
    {
        using var context = AssemblyPlan.FromFiles([Samples.A, Samples.B]).CreateContext("late-cleanup");
        var root = context.Require("SampleA");
        var loader = context.LoadContext;
        var type = root.GetType("SampleA.Alpha", true)!;
        var instance = Activator.CreateInstance(type);
        var useBeta = type.GetMethod("UseBeta")!;
        Assert.Null(context.Get("SampleB"));
        var finished = false;
        loader.Unloading += _ =>
        {
            Assert.Throws<ObjectDisposedException>(() => ContextRegistry.Acquire(context.Id));
            Assert.Equal("alpha-beta", useBeta.Invoke(instance, null));
        };
        loader.Unloading += _ => finished = true;
        context.Dispose();
        Assert.True(finished);
        return (context.Id, [new(loader, true), new(root, true)]);
    }

    [Fact]
    public void 最后一次访问触发卸载失败_保留加载器和来源直到按编号重试()
    {
        var laterCallbackRan = false;
        var (child, source, references) = FailOnLastAccess(() => laterCallbackRan = true);
        Collect();
        Assert.All(references, r => Assert.True(r.IsAlive));
        var failed = Info(child);
        Assert.Equal(ContextState.UnloadFailed, failed.State);
        Assert.Contains("unload callback failed", failed.UnloadError);
        Assert.Equal(source, failed.SharedId);
        Assert.Equal(ContextState.Retiring, Info(source).State);
        Assert.Equal(1, Info(source).ActiveAccesses);
        Assert.Throws<ObjectDisposedException>(() => ContextRegistry.Acquire(child));
        ContextRegistry.RetryUnload(child);
        Assert.False(laterCallbackRan);
        Assert.Equal(failed.UnloadError, Info(child).UnloadError);
        Assert.Equal(0, Info(source).ActiveAccesses);
        AssertCollected(child, references);
        Assert.Equal(failed.UnloadError, Info(child).UnloadError);
        Assert.Equal(ContextState.Unloaded, Info(source).State);
    }

    // 让最后一次归还凭证触发卸载失败，返回两个环境的编号及用于检查回收的弱引用。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Child, long Source, WeakReference[] References) FailOnLastAccess(Action laterCallback)
    {
        var source = AssemblyPlan.FromFiles([Samples.B]).CreateContext("retry");
        var shared = source.Require("SampleB");
        var child = AssemblyPlan.FromFiles([Samples.A], [shared], provider: shared).CreateContext("retry-child");
        var root = child.Require("SampleA");
        var loader = child.LoadContext;
        loader.Unloading += _ => throw new InvalidOperationException("unload callback failed");
        loader.Unloading += _ => laterCallback();
        var access = ContextRegistry.Acquire(child.Id);
        source.Dispose();
        child.Dispose();
        Assert.Throws<InvalidOperationException>(access.Dispose);
        return (child.Id, source.Id, [new(loader, true), new(root, true), new(shared, true)]);
    }

    [Fact]
    public void 创建者可以在卸载回调失败后再次释放()
    {
        var assemblies = Assemblies.FromFiles([Samples.C]);
        using var context = assemblies.CreateContext("retry", "SampleC");
        var loader = AssemblyLoadContext.GetLoadContext(context.Require("SampleC"));
        Assert.NotNull(loader);
        loader.Unloading += _ => throw new InvalidOperationException("cleanup failed");
        Assert.Throws<InvalidOperationException>(context.Dispose);
        Assert.Equal(ContextState.UnloadFailed, Info(context.Id).State);
        context.Dispose();
        context.Dispose();
        Assert.Equal(ContextState.Unloading, Info(context.Id).State);
        Assert.Contains("cleanup failed", Info(context.Id).UnloadError);
        GC.KeepAlive(loader);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 外部直接卸载不会继续登记为现役_由持有者再次确认(bool throws)
    {
        var (id, references) = UnloadDirectly(throws);
        AssertCollected(id, references);
    }

    // 直接卸载底层加载器，再由环境确认退役结果。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Id, WeakReference[] References) UnloadDirectly(bool throws)
    {
        using var context = AssemblyPlan.FromFiles([Samples.C]).CreateContext("direct");
        var assembly = context.Require("SampleC");
        var loader = AssemblyLoadContext.GetLoadContext(assembly)!;
        if (throws)
        {
            loader.Unloading += _ => throw new InvalidOperationException("external failure");
            Assert.Throws<InvalidOperationException>(loader.Unload);
        }
        else loader.Unload();
        Assert.Equal(ContextState.UnloadFailed, Info(context.Id).State);
        Assert.Contains("External unload", Info(context.Id).UnloadError);
        Assert.Throws<ObjectDisposedException>(() => context.Get("SampleC"));
        context.Dispose();
        Assert.Equal(ContextState.Unloading, Info(context.Id).State);
        return (context.Id, [new(loader, true), new(assembly, true)]);
    }

    [Fact]
    public void 持有已释放的环境对象不影响加载器和私有程序集回收()
    {
        var context = AssemblyPlan.FromFiles([Samples.A, Samples.B]).CreateContext("released");
        var references = LoadAndRelease(context);
        AssertCollected(context.Id, references);
        GC.KeepAlive(context);
    }

    // 只让环境对象和弱引用离开此调用栈，避免测试自身保留加载器或程序集。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] LoadAndRelease(AssemblyContext context)
    {
        using (context)
        {
            return [new(context.LoadContext, true), new(context.Require("SampleA"), true),
                new(context.Require("SampleB"), true)];
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 外部持有加载器或私有依赖时不能报告回收(bool holdLoader)
    {
        var (id, references) = HoldAfterRetirement(holdLoader);
        AssertCollected(id, references);
        Assert.DoesNotContain(ContextRegistry.FindByAssembly("SampleB"), c => c.Id == id);
        Assert.Contains(Info(id).Assemblies, a => a.Name == "SampleB");
    }

    // 在外部仍持有加载器或程序集时检查退役状态，返回后再检查回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Id, WeakReference[] References) HoldAfterRetirement(bool holdLoader)
    {
        var (id, holder, references) = Retire(holdLoader);
        Collect();
        Assert.Equal(ContextState.Unloading, Info(id).State);
        Assert.Contains(Info(id).Assemblies, a => a.Name == "SampleB" && a.SourceId == id);
        Assert.Contains(ContextRegistry.FindByAssembly("SampleB"), c => c.Id == id);
        GC.KeepAlive(holder);
        return (id, references);
    }

    // 释放环境，并按参数保留加载器或私有依赖的强引用。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Id, object Holder, WeakReference[] References) Retire(bool holdLoader)
    {
        using var context = AssemblyPlan.FromFiles([Samples.A, Samples.B]).CreateContext("held");
        var root = context.Require("SampleA");
        var dependency = context.Require("SampleB");
        var loader = context.LoadContext;
        return (context.Id, holdLoader ? loader : dependency, [new(loader, true), new(root, true), new(dependency, true)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 显式请求私有或共享程序集时冷暖缓存都校验令牌(bool shared)
    {
        var plan = AssemblyPlan.FromFiles([Samples.C]);
        using var source = plan.CreateContext("identity");
        var contract = source.Require("SampleC");
        var selected = shared ? AssemblyPlan.FromFiles([], [contract], provider: contract) : plan;
        using var child = selected.CreateContext("identity-child");
        var mismatch = new AssemblyName("SampleC, PublicKeyToken=1122334455667788");
        Assert.Throws<FileLoadException>(() => child.LoadFromAssemblyName(mismatch));
        var valid = child.LoadFromAssemblyName(new AssemblyName("SampleC"));
        Assert.Throws<FileLoadException>(() => child.LoadFromAssemblyName(mismatch));
        Assert.Same(valid, child.LoadFromAssemblyName(valid.GetName()));
    }

    [Fact]
    public void 取消不改现役_替换后旧借用仍按原来源延迟加载()
    {
        var plan = AssemblyPlan.FromFiles([Samples.C]);
        using var active = plan.CreateContext("versions", instanceId: 1, generation: 1);
        var nextPlan = AssemblyPlan.FromFiles([Samples.Cv2]);
        using var cancelled = nextPlan.CreateCandidate(active, 2);
        cancelled.Dispose();
        Assert.Throws<InvalidOperationException>(() => cancelled.Replace(active));
        Assert.Equal(ContextState.Active, Info(active.Id).State);

        var oldAssembly = active.Require("SampleC");
        var oldPlan = AssemblyPlan.FromFiles([], [oldAssembly], provider: oldAssembly);
        using var old = oldPlan.CreateContext("old");
        using var candidate = nextPlan.CreateCandidate(active, 3);
        var nextAssembly = candidate.Require("SampleC");
        Assert.Equal(ContextState.Candidate, Info(candidate.Id).State);
        Assert.Equal(active.Id, Info(candidate.Id).ReplacesId);
        Assert.Equal(active.Id, Info(old.Id).SharedId);
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([], [nextAssembly], provider: nextAssembly));
        candidate.Replace(active);
        Assert.Equal(ContextState.Active, Info(candidate.Id).State);
        Assert.Equal(ContextState.Retiring, Info(active.Id).State);
        Assert.Throws<ObjectDisposedException>(() => oldPlan.CreateContext("stale"));
        active.Dispose();
        using var next = AssemblyPlan.FromFiles([], [nextAssembly], provider: nextAssembly).CreateContext("next");
        Assert.Equal(candidate.Id, Info(next.Id).SharedId);
        Assert.Same(nextAssembly, next.Require("SampleC"));
        Assert.Same(oldAssembly, old.LoadFromAssemblyName(new AssemblyName("SampleC")));
        Assert.Contains(Info(old.Id).Assemblies, a => a.Name == "SampleC" && a.SourceId == active.Id);
        old.Dispose();
        Assert.Equal(ContextState.Unloading, Info(active.Id).State);
        GC.KeepAlive(oldAssembly);
    }

    [Fact]
    public void 旧代卸载失败不撤销已确认的切换()
    {
        var plan = AssemblyPlan.FromFiles([Samples.C]);
        using var previous = plan.CreateContext("switch");
        using var next = plan.CreateCandidate(previous, 2);
        previous.LoadContext.Unloading += _ => throw new InvalidOperationException("cleanup failed");
        next.Replace(previous);
        Assert.Equal(ContextState.Retiring, Info(previous.Id).State);
        Assert.Throws<InvalidOperationException>(previous.Dispose);
        Assert.Equal(ContextState.UnloadFailed, Info(previous.Id).State);
        Assert.Equal(ContextState.Active, Info(next.Id).State);
        ContextRegistry.RetryUnload(previous.Id);
        Assert.Equal(ContextState.Active, Info(next.Id).State);
    }

    // 按编号取得环境记录，记录不存在时测试失败。
    private static ContextInfo Info(long id) => Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(id));

    // 检查加载器和程序集是否已回收，以及登记表是否反映了回收结果。
    private static void AssertCollected(long id, WeakReference[] references)
    {
        for (var i = 0; i < 15 && references.Any(r => r.IsAlive); i++) Collect();
        Assert.All(references, r => Assert.False(r.IsAlive));
        Assert.Equal(ContextState.Unloaded, Info(id).State);
    }

    // 触发垃圾回收，等待终结器执行后再次回收。
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
