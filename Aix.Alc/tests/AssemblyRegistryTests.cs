using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

public sealed class AssemblyRegistryTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-registry-");

    public AssemblyRegistryTests()
    {
        Samples.RequireAll();
        Metadata.Clear();
    }

    public void Dispose()
    {
        Metadata.Clear();
        _dir.Delete(true);
    }

    private string Copy(string source)
    {
        var path = Path.Combine(_dir.FullName, Path.GetFileName(source));
        File.Copy(source, path, true);
        return path;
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
        Metadata.Scan([_dir.FullName]);
        File.Delete(file);
        var plan = AssemblyPlan.FromRoot(file);
        using var one = ContextRegistry.CreateService("first", 1, 1, plan);
        using var two = ContextRegistry.CreateService("second", 2, 1, plan);
        var a = one.Require(file).GetType("Counter", true)!.GetField("Count")!;
        var b = two.Require(file).GetType("Counter", true)!.GetField("Count")!;
        a.SetValue(null, 42);
        Assert.Equal(42, a.GetValue(null));
        Assert.Equal(0, b.GetValue(null));
    }

    [Fact]
    public void 同一路径改为不同程序集必须明确删除原名字()
    {
        var file = Copy(Samples.C);
        var current = AssemblyRegistry.FromFiles([file]);
        File.Copy(Samples.B, file, true);
        Assert.Throws<FileLoadException>(() => current.Prepare([file]));
        var next = current.Prepare([file], ["SampleC"]);
        Assert.Same(next.Get("SampleB"), next.GetByFile(file));
        Assert.Null(next.Get("SampleC"));
    }

    [Fact]
    public void 变动列表之外不读盘_按名字和路径取到同一份内容()
    {
        var file = Copy(Samples.C);
        var b = Copy(Samples.B);
        Metadata.Scan([_dir.FullName]);
        var first = AssemblyRegistry.Current;
        File.Delete(b);
        var same = first.Prepare([file]);
        Assert.Same(first.Get("SampleC"), same.GetByFile(file));
        Copy(Samples.Cv2);
        var next = first.Prepare([file, Samples.A]);
        Assert.Same(first.Get("SampleB"), next.GetByFile(b));
        Assert.Same(next.GetByFile(file), next.Get("samplec"));
        Assert.NotSame(first.Get("SampleC"), next.Get("SampleC"));
        Assert.Null(first.Get("SampleA"));
        Assert.Same(first, AssemblyRegistry.Current);
        File.Delete(file);
        Assert.True(next.TryPublish());
        Assert.Equal(first.Generation + 1, next.Generation);
        Assert.Same(next, AssemblyRegistry.Current);
        Assert.False(same.TryPublish());
        var removed = next.Prepare([], ["samplec"]);
        Assert.True(removed.TryPublish());
        Assert.Null(removed.GetByFile(file));
        Assert.Null(Metadata.Get("SampleC"));
        Assert.NotNull(next.GetByFile(file));
    }

    [Fact]
    public void 模块编号未变也要比较原始内容_读者不能修改快照()
    {
        var file = Copy(Samples.C);
        var first = AssemblyRegistry.FromFiles([file]);
        var meta = first.Get("SampleC")!;
        meta.Name.Name = "Changed";
        Assert.Equal("SampleC", meta.Name.Name);
        using var a = meta.OpenStream();
        using var b = meta.OpenStream();
        Assert.False(a.CanWrite);
        Assert.False(Assert.IsType<MemoryStream>(a).TryGetBuffer(out _));
        Assert.Equal(a.ReadByte(), b.ReadByte());
        using (var stream = File.Open(file, FileMode.Append)) stream.WriteByte(1);
        var changed = first.Prepare([file]).Get("SampleC")!;
        Assert.Equal(meta, changed);
        Assert.NotSame(meta, changed);
        using var c = changed.OpenStream();
        Assert.Equal(a.Length + 1, c.Length);
    }

    [Fact]
    public void 失败和放弃都不影响现役_移除被引用项不能发布()
    {
        Copy(Samples.A);
        Copy(Samples.B);
        Metadata.Scan([_dir.FullName]);
        var current = AssemblyRegistry.Current;
        Assert.Throws<FileLoadException>(() => current.Prepare([Samples.C, Samples.Cv2]));
        Assert.Throws<FileLoadException>(() => current.Prepare([], ["SampleB"]).TryPublish());
        Assert.Throws<FileNotFoundException>(() => current.Prepare([Path.Combine(_dir.FullName, "missing.dll")]));
        Assert.False(AssemblyRegistry.FromFiles([Samples.C]).TryPublish());
        _ = current.Prepare([Samples.C]);
        Assert.Same(current, AssemblyRegistry.Current);
        Assert.Null(Metadata.Get("SampleC"));
        Assert.NotNull(Metadata.Get("SampleB"));
    }

    [Fact]
    public async Task 同代候选并发提交只有一个成功_落选者的后继也不能发布()
    {
        var current = AssemblyRegistry.Current;
        var left = current.Prepare([Samples.B]);
        var right = current.Prepare([Samples.C]);
        var results = await Task.WhenAll(Task.Run(left.TryPublish), Task.Run(right.TryPublish));
        Assert.NotEqual(results[0], results[1]);
        Assert.Same(results[0] ? left : right, AssemblyRegistry.Current);
        Assert.False((results[0] ? right : left).Prepare([]).TryPublish());
        Assert.Single(Metadata.Metas());
    }

    [Fact]
    public void 发布后不保留历史登记表和已替换的内容()
    {
        var (registry, entry) = Replace(Copy(Samples.C));
        for (var i = 0; i < 10 && (registry.IsAlive || entry.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(registry.IsAlive);
        Assert.False(entry.IsAlive);
        Assert.NotNull(Metadata.Get("SampleC"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference, WeakReference) Replace(string file)
    {
        Metadata.Scan([Path.GetDirectoryName(file)!]);
        var old = AssemblyRegistry.Current;
        File.Copy(Samples.Cv2, file, true);
        Assert.True(old.Prepare([file]).TryPublish());
        return (new WeakReference(old), new WeakReference(old.Get("SampleC")));
    }
}
