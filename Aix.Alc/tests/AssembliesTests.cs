using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证程序集集合的查询、独立装载和版本更新。
public sealed class AssembliesTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-assemblies-");

    public AssembliesTests()
    {
        Samples.RequireAll();
    }

    public void Dispose() => _dir.Delete(true);

    // 将样例复制到测试目录，返回副本路径。
    private string Copy(string source)
    {
        var path = Path.Combine(_dir.FullName, Path.GetFileName(source));
        File.Copy(source, path, true);
        return path;
    }

    [Fact]
    public void 按程序集名称查询依赖_支持递归和循环引用_不依赖文件名()
    {
        var definitions = new[] { "Player", "Inventory", "Mail", "Item" }.ToDictionary(name => name,
            name => new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly));
        var types = definitions.ToDictionary(pair => pair.Key,
            pair => pair.Value.DefineDynamicModule(pair.Key).DefineType(pair.Key, TypeAttributes.Public));
        types["Player"].DefineField("Inventory", types["Inventory"], FieldAttributes.Public);
        types["Player"].DefineField("Mail", types["Mail"], FieldAttributes.Public);
        types["Inventory"].DefineField("Item", types["Item"], FieldAttributes.Public);
        types["Mail"].DefineField("Item", types["Item"], FieldAttributes.Public);
        types["Item"].DefineField("Owner", types["Player"], FieldAttributes.Public);
        foreach (var type in types.Values) type.CreateType();
        foreach (var (name, definition) in definitions)
            definition.Save(Path.Combine(_dir.FullName, $"renamed-{name}.dll"));

        var assemblies = Assemblies.Scan([_dir.FullName]);
        Assert.Equal(4, assemblies.Count);
        Assert.Equal(["Inventory", "Mail"], Names(assemblies.Dependencies("player")));
        Assert.Equal(["Inventory", "Item", "Mail"], Names(assemblies.Dependencies("Player", recursive: true)));
        Assert.Equal(["Inventory", "Mail"], Names(assemblies.Dependents("ITEM")));
        Assert.Equal(["Inventory", "Mail", "Player"], Names(assemblies.Dependents("Item", recursive: true)));
        Assert.Throws<FileLoadException>(() => assemblies.Dependencies("Unknown"));
        Assert.Throws<FileLoadException>(() => assemblies.Dependents("Unknown"));

        static string[] Names(IEnumerable<Metadata> items) => [.. items.Select(m => m.Identity.Name).Order()];
    }

    [Fact]
    public void 默认环境提供的程序集不能作为私有入口()
    {
        var assemblies = Assemblies.FromFiles([typeof(Metadata).Assembly.Location]);
        Assert.Throws<FileLoadException>(() => assemblies.CreateContext("demo", "Aix.Alc"));
    }

    public interface IPlugin;

    [Fact]
    public void 插件可以显式借用接口_扫描时不从默认环境补回删除的业务契约()
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Plugin"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("Plugin").DefineType("Plugin", TypeAttributes.Public);
        type.AddInterfaceImplementation(typeof(IPlugin));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.CreateType();
        var file = Path.Combine(_dir.FullName, "Plugin.dll");
        assembly.Save(file);
        var contract = typeof(IPlugin).Assembly;
        var source = Assemblies.FromFiles([file, contract.Location]);
        var assemblies = source.Update([], [contract.GetName().Name!]);
        using var types = assemblies.ScanTypes();
        Assert.Throws<FileNotFoundException>(() => Assert.Single(types).GetInterfaces());
        Assert.Throws<FileLoadException>(() => assemblies.CreateContext("missing", "Plugin"));
        using var context = assemblies.CreateContext("plugin", "Plugin", contract);
        var plugin = context.Require("Plugin").GetType("Plugin", true)!;
        Assert.IsAssignableFrom<IPlugin>(Activator.CreateInstance(plugin));
    }

    [Fact]
    public void 依赖查询只列出集合内的文件_缺失依赖时拒绝创建环境()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);
        var next = assemblies.Update([], ["SampleB"]);
        Assert.Same(assemblies.Get("SampleB"), Assert.Single(assemblies.Dependencies("SampleA")));
        Assert.Empty(next.Dependencies("SampleA"));
        Assert.Throws<FileLoadException>(() => next.CreateContext("incomplete", "SampleA"));
        using var context = assemblies.CreateContext("original", "SampleA");
        Assert.Null(context.Get("SampleA"));
        Assert.Equal("SampleA", context.Require("SampleA").GetName().Name);
        Assert.Throws<FileLoadException>(() => context.Require("SampleC"));
    }

    [Fact]
    public void 同一路径扫描两次_两份集合可以同时使用不同版本()
    {
        var file = Copy(Samples.C);
        var first = Assemblies.Scan([_dir.FullName]);
        Copy(Samples.Cv2);
        var second = Assemblies.Scan([_dir.FullName]);
        var replacement = Metadata.Read(file);
        File.Delete(file);

        Assert.NotEqual(first.Get("SampleC")?.Guid, replacement.Guid);
        Assert.Equal(replacement.Guid, second.GetByFile(file)?.Guid);
        using var old = first.CreateContext("old", "SampleC");
        using var next = second.CreateContext("new", "SampleC");
        Assert.Equal(first.GetByFile(file)?.Guid, old.Require("SampleC").ManifestModule.ModuleVersionId);
        Assert.Equal(replacement.Guid, next.Require("samplec").ManifestModule.ModuleVersionId);
    }

    [Fact]
    public void 独立建表时同一路径只读一次_同名文件放在不同路径则报错()
    {
        var copy = Copy(Samples.C);
        var assemblies = Assemblies.FromFiles([copy, copy]);
        Assert.Same(Assert.Single(assemblies), assemblies.GetByFile(copy));
        Assert.Throws<FileLoadException>(() => Assemblies.FromFiles([copy, Samples.C]));
    }

    [Fact]
    public async Task 同名不同版本并发扫描互不影响()
    {
        var results = await Task.WhenAll(new[] { Samples.C, Samples.Cv2 }.Select(file =>
            Task.Run(() => Assemblies.Scan([Path.GetDirectoryName(file)!]))));
        Assert.Equal(Metadata.Read(Samples.C).Guid, Assert.Single(results[0]).Guid);
        Assert.Equal(Metadata.Read(Samples.Cv2).Guid, Assert.Single(results[1]).Guid);
    }

    [Fact]
    public void 同一份内容创建两个服务环境_静态字段互不影响()
    {
        var file = Path.Combine(_dir.FullName, "State.dll");
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("State"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("State").DefineType("Counter", TypeAttributes.Public);
        type.DefineField("Count", typeof(int), FieldAttributes.Public | FieldAttributes.Static);
        type.CreateType();
        assembly.Save(file);
        var assemblies = Assemblies.Scan([_dir.FullName]);
        File.Delete(file);
        using var one = assemblies.CreateContext("first", "State");
        using var two = assemblies.CreateContext("second", "State");
        var a = one.Require("State").GetType("Counter", true)!.GetField("Count")!;
        var b = two.Require("State").GetType("Counter", true)!.GetField("Count")!;
        a.SetValue(null, 42);
        Assert.Equal(42, a.GetValue(null));
        Assert.Equal(0, b.GetValue(null));
    }

    [Fact]
    public void 同一路径改为不同程序集必须明确删除原名字()
    {
        var file = Copy(Samples.C);
        var current = Assemblies.FromFiles([file]);
        File.Copy(Samples.B, file, true);
        var error = Assert.Throws<ArgumentException>(() => current.Update([file]));
        Assert.Contains(file, error.Message);
        var next = current.Update([file], ["SampleC"]);
        Assert.Same(next.Get("SampleB"), next.GetByFile(file));
        Assert.Null(next.Get("SampleC"));
    }

    [Fact]
    public void 变动列表之外不读盘_按名字和路径取到同一份内容()
    {
        var file = Copy(Samples.C);
        var b = Copy(Samples.B);
        var first = Assemblies.Scan([_dir.FullName]);
        using var lifetime = first.Initialize();
        File.Delete(b);
        var same = first.Update([file]);
        Assert.Same(first.Get("SampleC"), same.GetByFile(file));
        Copy(Samples.Cv2);
        var next = first.Update([file, Samples.A]);
        Assert.Same(first.Get("SampleB"), next.GetByFile(b));
        Assert.Same(next.GetByFile(file), next.Get("samplec"));
        Assert.NotSame(first.Get("SampleC"), next.Get("SampleC"));
        Assert.Null(first.Get("SampleA"));
        File.Delete(file);
        Assert.True(next.TryPublish());
        Assert.Same(next, Assemblies.Current);
        Assert.False(same.TryPublish());
        var removed = next.Update([], ["samplec"]);
        Assert.True(removed.TryPublish());
        Assert.Null(removed.GetByFile(file));
        Assert.Null(Assemblies.Current.Get("SampleC"));
        Assert.NotNull(next.GetByFile(file));
    }

    [Fact]
    public void 模块编号未变也要比较原始内容_读者不能修改快照()
    {
        var file = Copy(Samples.C);
        var first = Assemblies.FromFiles([file]);
        var meta = first.Get("SampleC")!;
        meta.Name.Name = "Changed";
        Assert.Equal("SampleC", meta.Name.Name);
        using var a = meta.OpenStream();
        using var b = meta.OpenStream();
        Assert.False(a.CanWrite);
        Assert.False(Assert.IsType<MemoryStream>(a).TryGetBuffer(out _));
        Assert.Equal(a.ReadByte(), b.ReadByte());
        using (var stream = File.Open(file, FileMode.Append)) stream.WriteByte(1);
        var changed = first.Update([file]).Get("SampleC")!;
        Assert.Equal(meta, changed);
        Assert.NotSame(meta, changed);
        using var c = changed.OpenStream();
        Assert.Equal(a.Length + 1, c.Length);
    }

    [Fact]
    public void 进程版本只由显式初始化和发布改变_结束时清理本次运行的最后版本()
    {
        var first = Assemblies.FromFiles([Samples.C]);
        Assert.Throws<InvalidOperationException>(() => Assemblies.Current);
        Assert.False(first.Update([]).TryPublish());
        using var owner = first.Initialize();
        var next = first.Update([Samples.Cv2]);
        Assert.Throws<InvalidOperationException>(() => next.Initialize());
        _ = Assemblies.Scan([_dir.FullName]);
        _ = Assemblies.FromFiles([]);
        _ = first.Update([]);
        Assert.Same(first, Assemblies.Current);
        Assert.True(next.TryPublish());
        Assert.Same(next, Assemblies.Current);
        var stale = next.Update([]);
        owner.Dispose();
        Assert.Throws<InvalidOperationException>(() => Assemblies.Current);

        using var another = next.Initialize();
        owner.Dispose();
        Assert.False(stale.TryPublish());
        Assert.Same(next, Assemblies.Current);
        Assert.True(next.Update([]).TryPublish());
    }

    [Fact]
    public void 失败和放弃都不影响现役_移除被引用项不能发布()
    {
        Copy(Samples.A);
        Copy(Samples.B);
        var current = Assemblies.Scan([_dir.FullName]);
        using var lifetime = current.Initialize();
        Assert.Throws<FileLoadException>(() => current.Update([Samples.C, Samples.Cv2]));
        Assert.Throws<FileLoadException>(() => current.Update([], ["SampleB"]).TryPublish());
        Assert.Throws<FileNotFoundException>(() => current.Update([Path.Combine(_dir.FullName, "missing.dll")]));
        Assert.False(Assemblies.FromFiles([Samples.C]).TryPublish());
        _ = current.Update([Samples.C]);
        Assert.Same(current, Assemblies.Current);
        Assert.Null(Assemblies.Current.Get("SampleC"));
        Assert.NotNull(Assemblies.Current.Get("SampleB"));
    }

    [Fact]
    public async Task 同代候选并发提交只有一个成功_落选者的后继也不能发布()
    {
        var current = Assemblies.FromFiles([]);
        using var lifetime = current.Initialize();
        var left = current.Update([Samples.B]);
        var right = current.Update([Samples.C]);
        var results = await Task.WhenAll(Task.Run(left.TryPublish), Task.Run(right.TryPublish));
        Assert.NotEqual(results[0], results[1]);
        Assert.Same(results[0] ? left : right, Assemblies.Current);
        Assert.False((results[0] ? right : left).Update([]).TryPublish());
        Assert.Single(Assemblies.Current);
    }

    [Fact]
    public void 发布后不保留历史登记表和已替换的内容()
    {
        var (owner, registry, entry) = Replace(Copy(Samples.C));
        using var lifetime = owner;
        for (var i = 0; i < 10 && (registry.IsAlive || entry.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(registry.IsAlive);
        Assert.False(entry.IsAlive);
        Assert.NotNull(Assemblies.Current.Get("SampleC"));
    }

    // 切换到新版 SampleC，返回本次运行的清理凭证以及旧集合和旧文件内容的弱引用。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IDisposable, WeakReference, WeakReference) Replace(string file)
    {
        var old = Assemblies.Scan([Path.GetDirectoryName(file)!]);
        File.Copy(Samples.Cv2, file, true);
        var owner = old.Initialize();
        Assert.True(old.Update([file]).TryPublish());
        return (owner, new WeakReference(old), new WeakReference(old.Get("SampleC")));
    }
}
