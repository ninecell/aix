using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证按特性查找声明与全量扫描使用相同的文件内容、类型身份和扫描范围。
public sealed class DeclarationTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-declarations-");

    public void Dispose() => _dir.Delete(true);

    // 在同一程序集内声明和使用特性。构造函数不能在扫描时执行。
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class ProbeAttribute : Attribute
    {
        public ProbeAttribute() => throw new InvalidOperationException("Metadata only");
    }

    [Probe]
    private class Source
    {
        [Probe]
        private static void First() { }

        [Probe]
        public void Second() { }
    }

    private sealed class Derived : Source;

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class LabelAttribute(string text) : Attribute
    {
        public string Text { get; } = text;
    }

    [Label("one"), Label("two")]
    private static void Labels() { }

    [Fact]
    public void 允许重复的特性逐条返回()
    {
        using var inspector = Assemblies.Scan([AppContext.BaseDirectory]).CreateTypeInspector();
        var labels = inspector.MethodsWithAttribute<LabelAttribute>();
        Assert.Equal(["one", "two"], labels.Select(m => (string?)m.Attribute.ConstructorArguments[0].Value).Order());
    }

    [Fact]
    public void 先查方法再查类型_同一文件只使用同一份元数据类型_不重复列出继承方法()
    {
        var path = typeof(DeclarationTests).Assembly.Location;
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]);
        using var inspector = assemblies.CreateTypeInspector();
        var methods = inspector.MethodsWithAttribute<ProbeAttribute>();
        Assert.Equal(["First", "Second"], methods.Select(m => m.Method.Name).Order());
        var (type, attribute) = Assert.Single(inspector.TypesWithAttribute<ProbeAttribute>());
        Assert.Same(inspector.Resolve<Source>(), type);
        Assert.Same(inspector.Resolve<ProbeAttribute>(), attribute.AttributeType);
        Assert.All(methods, m => Assert.Same(type, m.Method.DeclaringType));
        Assert.Equal(path, inspector.SourceFile(type));
        using var all = assemblies.CreateTypeInspector();
        all.Scan();
        Assert.Equal(all.Types.Select(t => t.AssemblyQualifiedName), inspector.Types.Select(t => t.AssemblyQualifiedName));
        Assert.Same(type, Assert.Single(inspector.TypesWithAttribute<ProbeAttribute>()).Type);
    }

    [Fact]
    public async Task 并发查找声明和读取全量列表时类型身份一致()
    {
        using var inspector = Assemblies.Scan([AppContext.BaseDirectory]).CreateTypeInspector();
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() => (i % 3) switch
        {
            0 => inspector.Types.Single(t => t.FullName == typeof(Source).FullName),
            1 => inspector.TypesWithAttribute<ProbeAttribute>().Single().Type,
            _ => inspector.MethodsWithAttribute<ProbeAttribute>().First().Method.DeclaringType
        })));
        Assert.All(results, type => Assert.Same(inspector.Resolve<Source>(), type));
    }

    [Fact]
    public void 查询只检查指定目标_不把为解析特性加载的依赖当成目标()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, typeof(ProbeAttribute).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector(["SampleA"]);
        Assert.Empty(inspector.MethodsWithAttribute<ProbeAttribute>());
        Assert.Empty(inspector.TypesWithAttribute<ProbeAttribute>());
        Assert.Single(inspector.Types);
    }

    [Fact]
    public void 同路径更新后只复用未变文件的声明索引_新旧查询互不影响()
    {
        var file = Path.Combine(_dir.FullName, "Plugin.dll");
        WritePlugin(file, markFirst: true);
        var first = Assemblies.FromFiles([file]);
        using var old = first.CreateTypeInspector();
        var unchanged = first.Update([file]);
        Assert.Same(first.Get("Plugin"), unchanged.Get("Plugin"));
        File.Delete(file);
        WritePlugin(file, markFirst: false);
        var next = unchanged.Update([file]);
        Assert.NotSame(first.Get("Plugin"), next.Get("Plugin"));
        File.Delete(file);

        // 两个文件的类型标识相同，只有各自文件内的标识与特性对应关系有效。
        using var current = next.CreateTypeInspector();
        var after = Assert.Single(current.TypesWithAttribute<ObsoleteAttribute>()).Type;
        var before = Assert.Single(old.TypesWithAttribute<ObsoleteAttribute>()).Type;
        Assert.Equal("After", after.Name);
        Assert.Equal("Before", before.Name);
        Assert.NotEqual(before.MetadataToken, after.MetadataToken);
        Assert.NotSame(old.Resolve<ObsoleteAttribute>(), current.Resolve<ObsoleteAttribute>());
        old.Dispose();
        Assert.Same(after, Assert.Single(current.TypesWithAttribute<ObsoleteAttribute>()).Type);
    }

    // 固定类型顺序，只改变特性所在的类型，便于发现错误复用的旧索引。
    private static void WritePlugin(string path, bool markFirst)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Plugin"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("Plugin");
        var before = module.DefineType("Before", TypeAttributes.Public);
        var after = module.DefineType("After", TypeAttributes.Public);
        var marked = markFirst ? before : after;
        marked.SetCustomAttribute(new CustomAttributeBuilder(typeof(ObsoleteAttribute).GetConstructor(Type.EmptyTypes)!, []));
        before.CreateType();
        after.CreateType();
        builder.Save(path);
    }

    [Fact]
    public void 删除文件后仍从集合中的原始内容查询()
    {
        var file = Path.Combine(_dir.FullName, "copy.dll");
        File.Copy(typeof(DeclarationTests).Assembly.Location, file);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]);
        var original = assemblies.Update([file]);
        File.Delete(file);
        using var inspector = original.CreateTypeInspector();
        Assert.Equal(file, inspector.SourceFile(Assert.Single(inspector.TypesWithAttribute<ProbeAttribute>()).Type));
        Assert.Equal(2, inspector.MethodsWithAttribute<ProbeAttribute>().Count);
    }

    [Fact]
    public void 不同程序集声明的同名特性不能混用()
    {
        var file = Path.Combine(_dir.FullName, "Lookalike.dll");
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Lookalike"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("Lookalike");
        // 在另一个程序集中重建同名的外层和嵌套类型，使特性的完整名称也相同。
        var outer = module.DefineType(typeof(DeclarationTests).FullName!, TypeAttributes.Public);
        var attr = outer.DefineNestedType(nameof(ProbeAttribute), TypeAttributes.NestedPublic, typeof(Attribute));
        attr.DefineDefaultConstructor(MethodAttributes.Public);
        var fake = attr.CreateType();
        outer.CreateType();
        var target = module.DefineType("Other", TypeAttributes.Public);
        target.SetCustomAttribute(new CustomAttributeBuilder(fake.GetConstructor(Type.EmptyTypes)!, []));
        target.CreateType();
        builder.Save(file);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]).Update([file]);
        using var inspector = assemblies.CreateTypeInspector();
        Assert.Equal(typeof(Source).FullName, Assert.Single(inspector.TypesWithAttribute<ProbeAttribute>()).Type.FullName);
        var other = Assert.Single(inspector.Types, t => t.Name == "Other");
        Assert.Equal(typeof(ProbeAttribute).FullName, Assert.Single(other.CustomAttributes).AttributeType.FullName);
    }

    [Fact]
    public void 保留未遍历完的查询也能回收无关程序集()
    {
        var (query, unused) = HoldQuery();
        for (var i = 0; i < 10 && unused.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(unused.IsAlive);
        GC.KeepAlive(query);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object, WeakReference) HoldQuery()
    {
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]).Update([Samples.C]);
        using var inspector = assemblies.CreateTypeInspector();
        var query = inspector.MethodsWithAttribute<ProbeAttribute>().GetEnumerator();
        Assert.True(query.MoveNext());
        return (query, new WeakReference(assemblies.Get("SampleC")));
    }

    [Fact]
    public void 释放后保留查询对象不影响无关文件回收()
    {
        var (inspector, unused) = Query();
        Assert.Throws<ObjectDisposedException>(() => inspector.MethodsWithAttribute<ProbeAttribute>());
        Assert.Throws<ObjectDisposedException>(() => inspector.TypesWithAttribute<ProbeAttribute>());
        Assert.Throws<ObjectDisposedException>(() => inspector.Types.Count);
        for (var i = 0; i < 10 && unused.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(unused.IsAlive);
        GC.KeepAlive(inspector);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (TypeInspector, WeakReference) Query()
    {
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]).Update([Samples.C]);
        using var inspector = assemblies.CreateTypeInspector();
        Assert.Single(inspector.TypesWithAttribute<ProbeAttribute>());
        return (inspector, new WeakReference(assemblies.Get("SampleC")));
    }
}
