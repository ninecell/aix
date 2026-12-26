using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证环境登记、共享借用和独立装载，并检查退役后的回收结果。
public sealed class ContextRegistryTests
{
    // 与 SampleA 放在同一目录下的 SampleB 文件路径。
    private static string B => Path.Combine(Path.GetDirectoryName(Samples.A)!, "SampleB.dll");

    [Fact]
    public void 同一计划的私有依赖各自装载_诊断能反查到两个实例()
    {
        var plan = AssemblyPlan.FromFiles([Samples.A, B]);
        using var one = ContextRegistry.CreateService("agent:1", 7, 1, plan);
        using var two = ContextRegistry.CreateService("agent:2", 8, 1, plan);
        var a = one.Require("SampleA");
        var b = two.Require("SampleA");
        Assert.NotSame(a, b);
        Assert.NotSame(Beta(a), Beta(b));
        Assert.Same(one.LoadContext, AssemblyLoadContext.GetLoadContext(Beta(a)));
        Assert.Same(two.LoadContext, AssemblyLoadContext.GetLoadContext(Beta(b)));
        var users = ContextRegistry.FindByAssembly("sampleb");
        Assert.Contains(users, x => x.Id == one.Id && x.InstanceId == 7 && x.Generation == 1);
        Assert.Contains(users, x => x.Id == two.Id && x.InstanceId == 8);
        Assert.Throws<FileLoadException>(() => one.LoadFromAssemblyName(new AssemblyName("SampleC")));
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([Samples.A], Beta(b)));
    }

    [Fact]
    public void 显式共享返回同一实例_释放借用前不退役提供方()
    {
        using var host = ContextRegistry.CreateShared("host", AssemblyPlan.FromFiles([B]));
        var shared = host.Require("SampleB");
        using var service = ContextRegistry.CreateService("agent", 1, 1, AssemblyPlan.FromFiles([Samples.A], shared));
        Assert.Same(shared, Beta(service.Require("SampleA")));
        Assert.Null(service.Get("SampleB"));
        Assert.Contains(ContextRegistry.GetInfo(service.Id)!.Assemblies,
            a => a.Name == "SampleB" && a.SourceId == host.Id);
        Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([B], shared));
        host.Dispose();
        Assert.Equal(ContextState.Retiring, ContextRegistry.GetInfo(host.Id)!.State);
        Assert.Throws<ObjectDisposedException>(() => ContextRegistry.Acquire(host.Id));
        service.Dispose();
        Assert.Equal(ContextState.Unloading, ContextRegistry.GetInfo(host.Id)!.State);
        GC.KeepAlive(shared);
    }

    [Fact]
    public void 现役和候选同名文件各读自己的内容_磁盘变化不影响延迟加载()
    {
        var dir = Directory.CreateTempSubdirectory("aix-versions-");
        try
        {
            var path = Path.Combine(dir.FullName, "module.dll");
            File.Copy(Samples.C, path);
            using var old = ContextRegistry.CreateService("same", 1, 1, AssemblyPlan.FromFiles([path]));
            File.Copy(Samples.Cv2, path, true);
            using var next = ContextRegistry.CreateService("same", 1, 2, AssemblyPlan.FromFiles([path]));
            File.Delete(path);
            Assert.NotEqual(old.Id, next.Id);
            Assert.Equal("gamma", Gamma(old.RequireFile(path)));
            Assert.Equal("gamma-v2", Gamma(next.RequireFile(path)));
            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromFiles([Samples.C, Samples.Cv2]));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void 只查已装载程序集会漏掉旧计划里尚未首次调用的依赖()
    {
        var dir = Directory.CreateTempSubdirectory("aix-late-");
        try
        {
            var root = Path.Combine(dir.FullName, "Caller.dll");
            var dependency = Path.Combine(dir.FullName, "SampleC.dll");
            WriteCaller(root);
            File.Copy(Samples.C, dependency);
            var registry = Assemblies.FromFiles([root, dependency]);
            using var lifetime = registry.Initialize();
            var plan = AssemblyPlan.FromSnapshot(registry, [root]);
            using var old = ContextRegistry.CreateService("login", 1, 1, plan);
            var caller = old.Require("Caller");

            File.Copy(Samples.Cv2, dependency, true);
            Assert.Null(old.Get("SampleC"));
            Assert.True(plan.IsPrivate("SampleC"));
            var candidate = registry.Update([dependency]);
            Assert.Same(registry.Get("Caller"), candidate.Get("Caller"));
            Assert.NotSame(registry.Get("SampleC"), candidate.Get("SampleC"));
            Assert.Same(registry.Get("SampleC"), Assert.Single(registry.Dependencies("Caller")));
            Assert.Same(candidate.Get("SampleC"), Assert.Single(candidate.Dependencies("Caller")));
            File.Delete(root);
            File.Delete(dependency);
            Assert.True(candidate.TryPublish());
            using var next = ContextRegistry.CreateService("login", 1, 2,
                AssemblyPlan.FromSnapshot(Assemblies.Current, [root]));
            Assert.Equal("gamma-v2", Call(next.Require("Caller")));
            Assert.Null(old.Get("SampleC"));
            Assert.Equal("gamma", Call(caller));
            Assert.NotSame(next.Get("SampleC"), old.Get("SampleC"));
        }
        finally { dir.Delete(true); }

        static string Call(Assembly assembly) => (string)assembly.GetType("Caller", true)!
            .GetMethod("Call")!.Invoke(null, null)!;
    }

    [Fact]
    public void 共享依赖没有列为入口也必须匹配快照()
    {
        var dir = Directory.CreateTempSubdirectory("aix-shared-");
        try
        {
            var root = Path.Combine(dir.FullName, "Caller.dll");
            WriteCaller(root);
            var first = Assemblies.FromFiles([root, Samples.C]);
            using var source = ContextRegistry.CreateShared("contract", AssemblyPlan.FromSnapshot(first, [Samples.C]));
            var shared = source.Require("SampleC");
            var plan = AssemblyPlan.FromSnapshot(first, [root], shared);
            var next = first.Update([Samples.Cv2]);
            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromSnapshot(next, [root], shared));
            using var old = ContextRegistry.CreateTemporary("old", plan);
            Assert.Same(shared, old.LoadFromAssemblyName(shared.GetName()));
        }
        finally { dir.Delete(true); }
    }

    // 生成一个调用 SampleC.Gamma.Name 的程序集，用来验证首次调用时加载的是哪一版依赖。
    private static void WriteCaller(string path)
    {
        using var source = ContextRegistry.CreateTemporary("emit", AssemblyPlan.FromFiles([Samples.C]));
        var gamma = source.Require("SampleC").GetType("SampleC.Gamma", true)!;
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Caller"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("Caller").DefineType("Caller", TypeAttributes.Public);
        var method = type.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(string), Type.EmptyTypes);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Newobj, gamma.GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Callvirt, gamma.GetMethod("Name")!);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(path);
    }

    [Fact]
    public void 访问期间允许读取_最后一个访问结束才卸载()
    {
        using var context = ContextRegistry.CreateTemporary("test", AssemblyPlan.FromFiles([Samples.C]));
        var assembly = context.Require("SampleC");
        using var access = ContextRegistry.Acquire(context.Id);
        context.Dispose();
        Assert.Same(assembly, access.Get("SampleC"));
        Assert.Equal(1, ContextRegistry.GetInfo(context.Id)!.ActiveAccesses);
        Assert.Throws<ObjectDisposedException>(() => context.Require("SampleC"));
        access.Dispose();
        access.Dispose();
        Assert.Throws<ObjectDisposedException>(() => access.Get("SampleC"));
        Assert.Equal(ContextState.Unloading, ContextRegistry.GetInfo(context.Id)!.State);
        GC.KeepAlive(assembly);
    }

    [Fact]
    public void 诊断快照不阻止私有环境及依赖回收()
    {
        var (snapshot, refs) = Retire();
        for (var i = 0; i < 15 && refs.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.All(refs, r => Assert.False(r.IsAlive));
        Assert.Equal(ContextState.Unloaded, ContextRegistry.GetInfo(snapshot.Id)!.State);
        Assert.Contains(snapshot.Assemblies, a => a.Name == "SampleB");
        Assert.Equal(ContextState.Active, snapshot.State);
    }

    // 释放私有环境，返回释放前的诊断信息和用于检查回收的弱引用。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (ContextInfo, WeakReference[]) Retire()
    {
        using var context = ContextRegistry.CreateTemporary("test", AssemblyPlan.FromFiles([Samples.A, B]));
        var a = context.Require("SampleA");
        var b = Beta(a);
        return (ContextRegistry.GetInfo(context.Id)!, [new(context.LoadContext), new(a), new(b)]);
    }

    [Fact]
    public void 缓存的计划不保留已经卸载的共享程序集()
    {
        var (plan, id, references) = RetireShared();
        for (var i = 0; i < 15 && references.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.All(references, r => Assert.False(r.IsAlive));
        Assert.Equal(ContextState.Unloaded, ContextRegistry.GetInfo(id)!.State);
        Assert.Throws<InvalidOperationException>(() => ContextRegistry.CreateTemporary("stale", plan));
    }

    // 释放共享环境及借用方，保留装载计划以检查它是否阻止回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (AssemblyPlan, long, WeakReference[]) RetireShared()
    {
        using var host = ContextRegistry.CreateShared("host", AssemblyPlan.FromFiles([B]));
        var shared = host.Require("SampleB");
        var plan = AssemblyPlan.FromFiles([Samples.A], shared);
        using var service = ContextRegistry.CreateService("agent", 10, 1, plan);
        var root = service.Require("SampleA");
        var refs = new[] { new WeakReference(host.LoadContext), new WeakReference(shared) };
        host.Dispose();
        Assert.Same(shared, Beta(root));
        return (plan, host.Id, refs);
    }

    [Fact]
    public void 同一批文件按入口限制可见范围_不回退到其他服务或默认环境()
    {
        var all = AssemblyPlan.FromFiles([Samples.A, B, Samples.C]);
        using var one = ContextRegistry.CreateService("agent", 7, 1, all.ForEntry("SampleA"));
        using var two = ContextRegistry.CreateService("chat", 8, 1, all.ForEntry("SampleC"));
        Assert.Equal("gamma", Gamma(two.Require("SampleC")));
        Assert.NotNull(Beta(one.Require("SampleA")));
        Assert.Throws<FileLoadException>(() => one.Require("SampleC"));
        Assert.Throws<FileLoadException>(() => one.RequireFile(Samples.C));
        Assert.Throws<FileLoadException>(() => one.LoadFromAssemblyName(new AssemblyName("SampleC")));
        Assert.Throws<FileLoadException>(() => two.LoadFromAssemblyName(typeof(ContextRegistryTests).Assembly.GetName()));
    }

    [Fact]
    public void 清单列出的共享依赖只绑定原实例_不能再作为私有入口()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var host = ContextRegistry.CreateShared("contracts", AssemblyPlan.FromSnapshot(assemblies, [B]));
        var shared = host.Require("SampleB");
        var plan = AssemblyPlan.FromSnapshot(assemblies, [Samples.A, B], shared);
        using var child = ContextRegistry.CreateTemporary("job", plan.ForEntry("SampleA"));
        Assert.Same(shared, Beta(child.Require("SampleA")));
        Assert.Null(child.Get("SampleB"));
        Assert.Throws<FileLoadException>(() => plan.ForEntry("SampleB"));
    }

    [Fact]
    public async Task 并发加载同一入口只绑定一次()
    {
        using var context = ContextRegistry.CreateService("parallel", 2, 1, AssemblyPlan.FromFiles([Samples.C]));
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => context.Require("SampleC"))));
        Assert.All(results, a => Assert.Same(results[0], a));
        Assert.Single(context.LoadContext.Assemblies);
    }

    // 返回 SampleA 实际使用的 SampleB 程序集。
    private static Assembly Beta(Assembly a)
    {
        var type = a.GetType("SampleA.Alpha", true)!;
        return (Assembly)type.GetMethod("BetaAssembly")!.Invoke(Activator.CreateInstance(type), null)!;
    }

    // 调用 Gamma.Name，通过返回值区分 SampleC 的两个版本。
    private static string Gamma(Assembly c)
    {
        var type = c.GetType("SampleC.Gamma", true)!;
        return (string)type.GetMethod("Name")!.Invoke(Activator.CreateInstance(type), null)!;
    }
}
