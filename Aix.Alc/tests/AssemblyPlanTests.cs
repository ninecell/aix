using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

// 验证单入口计划只借用必要来源，复用计划时每个环境仍有自己的私有类型。
public sealed class AssemblyPlanTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-plan-");

    public void Dispose() => _dir.Delete(true);

    // 生成同时引用 SampleB 和 SampleC 的插件。建计划前只写文件，不预加载实际提供方。
    private Assemblies Plugins()
    {
        var assemblies = Assemblies.FromFiles([Samples.B, Samples.C]);
        using var b = assemblies.CreateContext("emit-b", "SampleB");
        using var c = assemblies.CreateContext("emit-c", "SampleC");
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Plugin"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("Plugin").DefineType("Plugin", TypeAttributes.Public);
        type.DefineField("B", b.Require("SampleB").GetType("SampleB.Beta", true)!, FieldAttributes.Public);
        type.DefineField("C", c.Require("SampleC").GetType("SampleC.Gamma", true)!, FieldAttributes.Public);
        type.CreateType();
        var path = Path.Combine(_dir.FullName, "Plugin.dll");
        builder.Save(path);
        var plugins = Assemblies.FromFiles([path]);
        File.Delete(path);
        return plugins;
    }

    [Fact]
    public void 多个入口只枚举一次导出_失败或成功都不影响下一个计划()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);
        using var owner = assemblies.CreateContext("provider", "SampleB");
        var reads = 0;
        IEnumerable<AssemblyExport> Exports()
        {
            reads++;
            yield return owner.Export("SampleB");
        }

        var builder = new AssemblyPlan.Builder(assemblies, Exports());
        Assert.Throws<FileLoadException>(() => builder.Plan("SampleB"));
        var a = builder.Plan("SampleA");
        var c = builder.Plan("SampleC");
        Assert.Equal(1, reads);
        Assert.Equal(owner.Id, Assert.Single(a.Sources));
        Assert.Empty(c.Sources);
        Assert.False(c.IsPrivate("SampleA"));
        Assert.False(a.IsPrivate("SampleC"));
        Assert.Equal(0, owner.Snapshot().ActiveAccesses);
        owner.Dispose();
        using var child = c.CreateContext("independent");
        Assert.NotNull(child.Require("SampleC"));
        Assert.Throws<FileLoadException>(() => child.Require("SampleB"));
    }

    [Fact]
    public void 多来源计划可复用_提供方释放后已有环境仍能首次加载()
    {
        var plugins = Plugins();
        var assemblies = Assemblies.FromFiles([Samples.B, Samples.C]);
        using var b = assemblies.CreateContext("source", "SampleB");
        using var c = assemblies.CreateContext("source", "SampleC");
        var plan = plugins.Plan("Plugin", b.Export("sampleb"), c.Export("SampleC"));
        Assert.Equal(0, b.Snapshot().ActiveAccesses);
        Assert.Equal(0, c.Snapshot().ActiveAccesses);
        using var first = plan.CreateContext("plugin");
        using var second = plan.CreateContext("plugin");
        Assert.Equal(2, b.Snapshot().ActiveAccesses);
        Assert.Equal(2, c.Snapshot().ActiveAccesses);
        Assert.Null(first.Get("Plugin"));
        Assert.Null(b.Get("SampleB"));
        Assert.Null(c.Get("SampleC"));
        b.Dispose();
        c.Dispose();
        Assert.Throws<ObjectDisposedException>(() => plan.CreateContext("late"));
        Assert.Throws<ObjectDisposedException>(() => b.Export("SampleB"));

        var left = first.Require("Plugin").GetType("Plugin", true)!;
        var right = second.Require("Plugin").GetType("Plugin", true)!;
        Assert.NotSame(left, right);
        foreach (var (field, owner) in new[] { ("B", b), ("C", c) })
        {
            var dependency = left.GetField(field)!.FieldType;
            Assert.Same(dependency, right.GetField(field)!.FieldType);
            Assert.Same(owner.LoadContext, AssemblyLoadContext.GetLoadContext(dependency.Assembly));
        }
        Assert.Null(first.Get("SampleB"));
        Assert.Throws<FileLoadException>(() => first.Export("SampleB"));
        first.Dispose();
        Assert.Equal(1, b.Snapshot().ActiveAccesses);
        second.Dispose();
        Assert.Equal(ContextState.Unloading, b.Info.State);
        Assert.Equal(ContextState.Unloading, c.Info.State);
    }

    [Fact]
    public void 同一提供方只借一次_没有引用的来源不借用也不开放()
    {
        var plugins = Plugins();
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);
        using var source = AssemblyPlan.FromFiles([Samples.B, Samples.C]).CreateContext("shared");
        var b = source.Export("SampleB");
        var c = source.Export("SampleC");
        using (var child = plugins.CreateContext("two", "Plugin", b, c, b))
        {
            Assert.Equal(source.Id, Assert.Single(child.Info.SharedIds));
            Assert.Equal(1, source.Snapshot().ActiveAccesses);
            Assert.Same(child.Require("SampleC"), source.Get("SampleC"));
        }

        var plan = assemblies.Plan("SampleA", c);
        source.Dispose();
        using var single = plan.CreateContext("one");
        Assert.Empty(single.Info.SharedIds);
        Assert.Throws<FileLoadException>(() => single.Require("SampleC"));
        Assert.Same(single.Require("SampleB"), single.Get("SampleB"));
    }

    [Fact]
    public void 第二个来源已失效_失败时归还第一个来源()
    {
        var plugins = Plugins();
        var assemblies = Assemblies.FromFiles([Samples.B, Samples.C]);
        using var b = assemblies.CreateContext("b", "SampleB");
        using var c = assemblies.CreateContext("c", "SampleC");
        var plan = plugins.Plan("Plugin", b.Export("SampleB"), c.Export("SampleC"));
        var providers = new[] { b, c }.ToDictionary(context => context.Id);
        var ids = plan.Sources.ToArray();
        Assert.Equal(2, ids.Length);
        providers[ids[1]].Dispose();
        Assert.Throws<InvalidOperationException>(() => plan.CreateContext("stale"));
        Assert.Equal(0, providers[ids[0]].Snapshot().ActiveAccesses);
    }

    [Fact]
    public void 同名来源不能混用_同一模块编号也要比较文件内容()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var left = assemblies.CreateContext("same", "SampleB");
        using var right = assemblies.CreateContext("same", "SampleB");
        var export = left.Export("SampleB");
        Assert.Throws<FileLoadException>(() => assemblies.Plan("SampleA", export, right.Export("SampleB")));
        var copy = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, copy);
        using (var stream = File.Open(copy, FileMode.Append)) stream.WriteByte(1);
        var changed = assemblies.Update([copy]);
        Assert.Equal(assemblies.Get("SampleB"), changed.Get("SampleB"));
        Assert.Throws<FileLoadException>(() => changed.Plan("SampleA", export));
    }

    [Fact]
    public void 未引用的契约不校验版本_更新后首次引用才拒绝不匹配的文件()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B, Samples.Cv2]);
        using var owner = Assemblies.FromFiles([Samples.C]).CreateContext("source", "SampleC");
        var export = owner.Export("SampleC");
        var plan = assemblies.Plan("SampleA", export);
        using var child = plan.CreateContext("without-c");
        Assert.Empty(child.Info.SharedIds);
        Assert.NotNull(child.Require("SampleB"));

        // 更新同名入口，让它第一次引用 SampleC。
        var builder = new PersistedAssemblyBuilder(new AssemblyName("SampleA"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("SampleA").DefineType("Alpha", TypeAttributes.Public);
        type.DefineField("C", owner.Require("SampleC").GetType("SampleC.Gamma", true)!, FieldAttributes.Public);
        type.CreateType();
        var path = Path.Combine(_dir.FullName, "SampleA.dll");
        builder.Save(path);
        var updated = assemblies.Update([path]);
        var error = Assert.Throws<FileLoadException>(() => updated.Plan("SampleA", export));
        Assert.Contains("Shared assembly file changed", error.Message);
        Assert.NotNull(child.Require("SampleB"));
    }

    [Fact]
    public void 创建后绕过计划预装相同文件_借用者拒绝这个实例()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var provider = assemblies.CreateContext("source", "SampleB");
        using var child = assemblies.CreateContext("plugin", "SampleA", provider.Export("SampleB"));
        provider.LoadContext.LoadFromAssemblyPath(Path.GetFullPath(Samples.B));
        Assert.Throws<FileLoadException>(() => child.Require("SampleB"));
    }

    [Fact]
    public void 并发首次解析共享库只取得提供方的一份实例()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var source = assemblies.CreateContext("source", "SampleB");
        var plan = assemblies.Plan("SampleA", source.Export("SampleB"));
        var children = Enumerable.Range(0, 16).Select(i => plan.CreateContext($"child:{i}")).ToArray();
        try
        {
            source.Dispose();
            var results = new Assembly[children.Length];
            Parallel.For(0, results.Length, i => results[i] = children[i].Require("SampleB"));
            Assert.All(results, assembly => Assert.Same(results[0], assembly));
            Assert.Same(source.LoadContext, AssemblyLoadContext.GetLoadContext(results[0]));
        }
        finally
        {
            foreach (var child in children) child.Dispose();
        }
    }

    [Fact]
    public void 装载通知内另一个借用方能取得正在装入的同名实例()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var provider = assemblies.CreateContext("source", "SampleB");
        var plan = assemblies.Plan("SampleA", provider.Export("SampleB"));
        using var first = plan.CreateContext("first");
        using var second = plan.CreateContext("second");
        Assembly? nested = null;
        void OnLoad(object? sender, AssemblyLoadEventArgs args)
        {
            if (AssemblyLoadContext.GetLoadContext(args.LoadedAssembly) == provider.LoadContext)
                nested = second.Require("SampleB");
        }

        AppDomain.CurrentDomain.AssemblyLoad += OnLoad;
        try
        {
            var expected = first.Require("SampleB");
            Assert.Same(expected, nested);
            Assert.Same(expected, provider.Get("SampleB"));
        }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= OnLoad; }
    }

    [Fact]
    public void 装载通知内能再次解析同环境的其他契约()
    {
        var plugins = Plugins();
        using var provider = AssemblyPlan.FromFiles([Samples.B, Samples.C]).CreateContext("source");
        using var child = plugins.CreateContext("plugin", "Plugin", provider.Export("SampleB"), provider.Export("SampleC"));
        Assembly? nested = null;
        void OnLoad(object? sender, AssemblyLoadEventArgs args)
        {
            var assembly = args.LoadedAssembly;
            if (AssemblyLoadContext.GetLoadContext(assembly) == provider.LoadContext && assembly.GetName().Name == "SampleB")
                nested = child.Require("SampleC");
        }

        AppDomain.CurrentDomain.AssemblyLoad += OnLoad;
        try
        {
            Assert.Same(child.Require("SampleB"), provider.Get("SampleB"));
            Assert.NotNull(nested);
            Assert.Same(nested, provider.Get("SampleC"));
        }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= OnLoad; }
    }

    [Fact]
    public void 保留公开计划和导出描述不阻止旧环境回收()
    {
        var (plan, export, refs) = ReleasePlugin();
        for (var i = 0; i < 15 && refs.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.All(refs, r => Assert.False(r.IsAlive));
        Assert.Throws<InvalidOperationException>(() => plan.CreateContext("late"));
        GC.KeepAlive(export);
    }

    // 在单独的调用栈中使用并释放插件，避免局部变量干扰回收检查。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (AssemblyPlan, AssemblyExport, WeakReference[]) ReleasePlugin()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var provider = assemblies.CreateContext("source", "SampleB");
        var export = provider.Export("SampleB");
        var plan = assemblies.Plan("SampleA", export);
        using var plugin = plan.CreateContext("plugin");
        return (plan, export, [new(provider.LoadContext, true), new(plugin.LoadContext, true),
            new(plugin.Require("SampleA")), new(plugin.Require("SampleB"))]);
    }
}
