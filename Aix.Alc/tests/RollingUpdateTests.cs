using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 模拟一个进程目标下逐个更换装载环境，不涉及服务调度、状态迁移或资源交接。
public sealed class RollingUpdateTests
{
    [Fact]
    public async Task 私有依赖连续四版_发布不改绑旧环境_每版只采用已准备内容()
    {
        if (await TestProcess.Fork(this)) return;
        var dir = Directory.CreateTempSubdirectory("aix-private-");
        try
        {
            var file = Path.Combine(dir.FullName, "Caller.dll");
            var dependency = Path.Combine(dir.FullName, "SampleC.dll");
            WriteCaller(file);
            File.Copy(Samples.C, dependency);
            RegisterInitial(file, dependency);
            var references = new List<WeakReference>();
            for (var version = 2; version <= 4; version++)
                NextVersion(dependency, version, references);
            CheckCollected(references);
        }
        finally { dir.Delete(true); }
    }

    // 隔离测试自身在登记时使用的临时集合引用，避免影响旧版回收检查。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterInitial(string file, string dependency)
    {
        ProcessAssemblies.Register(Assemblies.FromFiles([file, dependency]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NextVersion(string file, int version, List<WeakReference> references)
    {
        var previous = ProcessAssemblies.Active;
        references.Add(new WeakReference(previous.Assemblies));
        references.Add(new WeakReference(previous.Assemblies.Find("SampleC")));
        var original = previous.Assemblies.Plan("Caller");
        using var old = original.CreateContext("before");
        Initialize(old, version - 1);
        Assert.Null(old.Get("SampleC"));
        var builder = new PersistedAssemblyBuilder(previous.Assemblies.Find("SampleC").Name, typeof(object).Assembly);
        var type = builder.DefineDynamicModule("SampleC").DefineType("SampleC.Gamma", TypeAttributes.Public);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var il = type.DefineMethod("Name", MethodAttributes.Public, typeof(string), Type.EmptyTypes).GetILGenerator();
        il.Emit(OpCodes.Ldstr, $"gamma-v{version}");
        il.Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(file);
        var pending = previous.Prepare([file]);
        var stale = previous.Prepare([]);
        File.WriteAllText(file, "replaced after prepare");
        var plan = pending.Assemblies.Plan("Caller");
        Assert.False(original.IsEquivalentTo(plan));
        Assert.True(pending.TryPublish());
        Assert.False(stale.TryPublish());
        using var next = plan.CreateContext("after");
        Initialize(next, version);
        Check(next, version, $"gamma-v{version}");
        Check(old, version - 1, version == 2 ? "gamma" : $"gamma-v{version - 1}");
        Track(old, references);
        Track(next, references);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(1000)]
    public async Task 一份目标计划分批切换_失败实例仍可迟加载_最后归还旧提供方(int count)
    {
        if (await TestProcess.Fork(this, count.ToString(), timeoutSeconds: 120)) return;
        var dir = Directory.CreateTempSubdirectory("aix-rolling-");
        try
        {
            var file = Path.Combine(dir.FullName, "Caller.dll");
            WriteCaller(file);
            var retired = new List<WeakReference>();
            var live = new List<WeakReference>();
            using (var current = new Running(count))
            {
                Switch(file, current, retired, live);
                // 在新版仍可调用时确认旧环境与失败候选都已回收。
                CheckCollected(retired);
                for (var i = 0; i < count; i++) Check(current.Users[i], -i - 1, "gamma-v2");
            }
            CheckCollected(live);
        }
        finally { dir.Delete(true); }
    }

    private sealed class Running(int count) : IDisposable
    {
        internal AssemblyContext[] Users { get; } = new AssemblyContext[count];
        internal AssemblyContext? Provider { get; set; }

        public void Dispose()
        {
            foreach (var user in Users) user?.Dispose();
            Provider?.Dispose();
        }
    }

    // 退出创建方法后再检查回收，避免测试局部变量延长环境和旧集合的生命周期。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Switch(string file, Running current, List<WeakReference> retired, List<WeakReference> live)
    {
        var initial = Assemblies.FromFiles([file, Samples.C]);
        ProcessAssemblies.Register(initial);
        retired.Add(new WeakReference(initial));
        retired.Add(new WeakReference(initial.Find("SampleC")));
        using var old = initial.CreateContext("shared", "SampleC");
        var plan = initial.Plan("Caller", old.Export("SampleC"));
        using var process = Process.GetCurrentProcess();
        var watch = Stopwatch.StartNew();
        var allocated = GC.GetTotalAllocatedBytes(true);
        var users = current.Users;
        for (var i = 0; i < users.Length; i++)
        {
            users[i] = plan.CreateContext($"agent:{i}");
            Initialize(users[i], i + 1);
            Track(users[i], retired);
        }
        var created = watch.Elapsed;
        Check(users[0], 1, "gamma");
        Track(old, retired);
        var target = Publish(file, current, plan, live);
        old.Dispose();
        Assert.Throws<ObjectDisposedException>(() => plan.CreateContext("old"));
        for (var i = 0; i < users.Length; i++)
        {
            if (i == users.Length - 1) FailLast(users, target, old, retired);
            Replace(users, i, target, live);
            if ((i + 1) % (users.Length / 4) == 0) VerifyBatch(users, i, target, old);
        }
        Assert.Equal(ContextState.Unloading, old.Info.State);
        Check(users[^1], -users.Length, "gamma-v2");
        Console.WriteLine($"contexts={users.Length} createMs={created.TotalMilliseconds:F1} " +
            $"switchMs={(watch.Elapsed - created).TotalMilliseconds:F1} " +
            $"allocated={GC.GetTotalAllocatedBytes(true) - allocated} peakWorkingSet={process.PeakWorkingSet64}");
    }

    private static AssemblyPlan Publish(string file, Running current, AssemblyPlan plan, List<WeakReference> live)
    {
        var pending = ProcessAssemblies.Active.Prepare([Samples.Cv2]);
        File.Delete(file);
        Assert.True(pending.TryValidate());
        var next = pending.Assemblies;
        Assert.True(pending.Changes.Affected.SetEquals(["Caller", "SampleC"]));
        using var scope = new SharingScope();
        var provider = scope.CreateContext(next.Plan("SampleC"), "shared");
        current.Provider = provider;
        Track(provider, live);
        live.Add(new WeakReference(provider.Require("SampleC"), true));
        var target = next.Plan("Caller", scope.Export(provider, "SampleC"));
        Assert.Same(plan.Owned("Caller"), target.Owned("Caller"));
        Assert.False(plan.IsEquivalentTo(target));
        Assert.Throws<FileLoadException>(() => target.CreateContext("premature"));
        scope.Publish();
        Assert.True(pending.TryPublish());
        return target;
    }

    // 候选必须先完成静态字段初始化和共享调用，出错时只清理本次候选。
    private static void Replace(AssemblyContext[] users, int index, AssemblyPlan plan, List<WeakReference> references)
    {
        var next = plan.CreateContext($"agent:{index}");
        try
        {
            Initialize(next, -index - 1);
            Track(next, references);
            Check(next, -index - 1, "gamma-v2");
            var expected = Assert.Single(plan.Sources);
            Assert.Contains(next.Snapshot().Assemblies, a => a.Name == "SampleC" && a.SourceId == expected);
        }
        catch
        {
            next.Dispose();
            throw;
        }
        var previous = users[index];
        users[index] = next;
        previous.Dispose();
    }

    private static void FailLast(AssemblyContext[] users, AssemblyPlan target, AssemblyContext old,
        List<WeakReference> retired)
    {
        var previous = users[^1];
        AppContext.SetSwitch("Caller.Fail", true);
        try
        {
            var error = Assert.Throws<TargetInvocationException>(() => Replace(users, users.Length - 1, target, retired));
            Assert.IsType<InvalidOperationException>(error.InnerException);
        }
        finally { AppContext.SetSwitch("Caller.Fail", false); }
        Assert.Same(previous, users[^1]);
        Assert.Equal(ContextState.Active, previous.Info.State);
        Assert.Equal(users.Length - 1, NewBorrowers(target));
        Assert.Equal(1, old.Snapshot().ActiveAccesses);
        Assert.Equal(ContextState.Retiring, old.Info.State);
        Assert.DoesNotContain(previous.Snapshot().Assemblies, a => a.Name == "SampleC");
        Check(previous, users.Length, "gamma");
        Assert.Contains(previous.Snapshot().Assemblies, a => a.Name == "SampleC" && a.SourceId == old.Id);
        Check(users[0], -1, "gamma-v2");
    }

    private static void VerifyBatch(AssemblyContext[] users, int index, AssemblyPlan target, AssemblyContext old)
    {
        Assert.Equal(users.Length - index - 1, old.Snapshot().ActiveAccesses);
        Assert.Equal(index + 1, NewBorrowers(target));
        // 最后一个实例留到失败后首次解析旧共享库。
        for (var j = 0; j < users.Length - 1; j++)
            Check(users[j], j <= index ? -j - 1 : j + 1, j <= index ? "gamma-v2" : "gamma");
    }

    private static int NewBorrowers(AssemblyPlan target)
    {
        var provider = Assert.IsType<ContextInfo>(ContextRegistry.GetInfo(Assert.Single(target.Sources)));
        return provider.ActiveAccesses;
    }

    private static void Track(AssemblyContext context, List<WeakReference> references)
    {
        references.Add(new WeakReference(context.LoadContext, true));
        foreach (var name in new[] { "Caller", "SampleC" })
            if (context.Get(name) is { } assembly) references.Add(new WeakReference(assembly, true));
    }

    private static void Initialize(AssemblyContext context, int value)
    {
        // 动态生成的 Caller 声明了公开静态字段 Value 和方法 Call。
        var field = context.Require("Caller").GetType("Caller", true)!.GetField("Value")!;
        Assert.Equal(0, field.GetValue(null));
        field.SetValue(null, value);
    }

    private static void Check(AssemblyContext context, int value, string expected)
    {
        // WriteCaller 固定生成公开类型 Caller、字段 Value 和方法 Call。
        var type = context.Require("Caller").GetType("Caller", true)!;
        Assert.Equal(value, type.GetField("Value")!.GetValue(null));
        Assert.Equal(expected, type.GetMethod("Call")!.Invoke(null, null));
    }

    private static void CheckCollected(List<WeakReference> references)
    {
        for (var i = 0; i < 12 && references.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.DoesNotContain(references, r => r.IsAlive);
        Console.WriteLine($"collected={references.Count}");
    }

    // 生成私有入口，静态字段用于检查实例隔离，方法执行时才需要共享库。
    private static void WriteCaller(string file)
    {
        using var source = AssemblyPlan.FromFiles([Samples.C]).CreateContext("emit");
        // SampleC.Gamma 的无参构造和 Name 方法均为公开成员。
        var gamma = source.Require("SampleC").GetType("SampleC.Gamma", true)!;
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Caller"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("Caller").DefineType("Caller", TypeAttributes.Public);
        const FieldAttributes field = FieldAttributes.Public | FieldAttributes.Static;
        type.DefineField("Value", typeof(int), field);
        var method = type.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(string), Type.EmptyTypes);
        var il = method.GetILGenerator();
        // 在真实的候选调用路径中模拟初始化失败，而非单独构造一个无关的错误计划。
        var flag = il.DeclareLocal(typeof(bool));
        var ok = il.DefineLabel();
        il.Emit(OpCodes.Ldstr, "Caller.Fail");
        il.Emit(OpCodes.Ldloca, flag);
        il.Emit(OpCodes.Call, typeof(AppContext).GetMethod(nameof(AppContext.TryGetSwitch))!);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldloc, flag);
        il.Emit(OpCodes.Brfalse, ok);
        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Throw);
        il.MarkLabel(ok);
        il.Emit(OpCodes.Newobj, gamma.GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Callvirt, gamma.GetMethod("Name")!);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(file);
    }
}
