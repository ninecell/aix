using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证进程登记、发布竞争以及旧集合的释放。
public sealed class ProcessAssembliesTests
{
    [Fact]
    public void 普通集合操作不依赖进程登记也不改变当前版本()
    {
        var first = Assemblies.FromFiles([Samples.C]);
        var independent = first.Update([Samples.Cv2]);
        Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => Assemblies.Current).Message);
        Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Prepare([])).Message);

        using var registration = ProcessAssemblies.Register(first);
        Assert.Contains("already initialized", Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Register(independent)).Message);
        _ = Assemblies.Scan([Path.GetDirectoryName(Samples.C)!]);
        _ = Assemblies.FromFiles([]);
        var other = first.Update([Samples.Cv2]);
        Assert.True(independent.Find("SampleC").SameContent(other.Find("SampleC")));
        Assert.Same(first, Assemblies.Current);
    }

    [Fact]
    public void 结束时清理最后版本_复用同一集合也不能跨运行发布()
    {
        using var owner = ProcessAssemblies.Register(Assemblies.FromFiles([Samples.C]));
        var next = ProcessAssemblies.Prepare([Samples.Cv2]);
        Assert.True(next.TryPublish());
        Assert.Same(next.Assemblies, Assemblies.Current);
        var stale = ProcessAssemblies.Prepare([]);
        owner.Dispose();
        Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => Assemblies.Current).Message);
        Assert.False(stale.TryPublish());

        using var another = ProcessAssemblies.Register(next.Assemblies);
        owner.Dispose();
        Assert.False(stale.TryPublish());
        Assert.Same(next.Assemblies, Assemblies.Current);
        Assert.True(ProcessAssemblies.Prepare([]).TryPublish());
    }

    [Fact]
    public void 枚举文件期间重启_不能把旧准备结果发布到新运行()
    {
        var first = Assemblies.FromFiles([Samples.C]);
        using var owner = ProcessAssemblies.Register(first);
        IDisposable? restarted = null;

        // 在 Prepare 已经开始、文件尚未读取时复用同一份初始集合。
        IEnumerable<string> Files()
        {
            owner.Dispose();
            restarted = ProcessAssemblies.Register(first);
            yield return Samples.Cv2;
        }

        try
        {
            var stale = ProcessAssemblies.Prepare(Files());
            Assert.False(stale.TryPublish());
            Assert.Same(first, Assemblies.Current);
        }
        finally { restarted?.Dispose(); }
    }

    [Fact]
    public void 枚举文件期间已有其他发布_内容相同也使旧准备结果失效()
    {
        var first = Assemblies.FromFiles([Samples.C]);
        using var registration = ProcessAssemblies.Register(first);
        var winner = ProcessAssemblies.Prepare([]);

        IEnumerable<string> Files()
        {
            Assert.True(winner.TryPublish());
            yield return Samples.Cv2;
        }

        var stale = ProcessAssemblies.Prepare(Files());
        Assert.Same(first.Get("SampleC"), winner.Assemblies.Get("SampleC"));
        Assert.False(stale.TryPublish());
        Assert.False(winner.TryPublish());
        Assert.Same(winner.Assemblies, Assemblies.Current);
    }

    [Fact]
    public void 准备失败放弃或删除必要依赖都不影响当前集合()
    {
        var current = Assemblies.FromFiles([Samples.A, Samples.B]);
        using var registration = ProcessAssemblies.Register(current);
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Prepare([Samples.C, Samples.Cv2]));
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Prepare([], ["SampleB"]).TryPublish());
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dll");
        Assert.Throws<FileNotFoundException>(() => ProcessAssemblies.Prepare([missing]));
        _ = ProcessAssemblies.Prepare([Samples.C]);
        Assert.Same(current, Assemblies.Current);
        Assert.Null(current.Get("SampleC"));
        Assert.NotNull(current.Get("SampleB"));
    }

    [Fact]
    public void 默认程序集不能删除或新增为私有文件()
    {
        var alc = typeof(Assemblies).Assembly.Location;
        var current = Assemblies.FromFiles([alc]);
        using (ProcessAssemblies.Register(current))
        {
            Assert.Throws<FileLoadException>(() => ProcessAssemblies.Prepare([], ["Aix.Alc"]).TryPublish());
            Assert.Same(current, Assemblies.Current);
        }

        var empty = Assemblies.FromFiles([]);
        using var registration = ProcessAssemblies.Register(empty);
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Prepare([alc]).TryPublish());
        Assert.Same(empty, Assemblies.Current);
    }

    [Fact]
    public void 默认程序集即使名称和模块编号不变也不能替换内容()
    {
        var file = typeof(Assemblies).Assembly.Location;
        var current = Assemblies.FromFiles([file]);
        using var registration = ProcessAssemblies.Register(current);
        var dir = Directory.CreateTempSubdirectory("aix-default-");
        try
        {
            var copy = Path.Combine(dir.FullName, Path.GetFileName(file));
            File.Copy(file, copy);
            // 只改变文件末尾的内容，保留程序集身份和模块编号。
            using (var stream = File.Open(copy, FileMode.Append)) stream.WriteByte(1);
            var pending = ProcessAssemblies.Prepare([copy]);
            var original = current.Find("Aix.Alc");
            var changed = pending.Assemblies.Find("Aix.Alc");
            Assert.Equal(original, changed);
            Assert.False(original.SameContent(changed));
            var error = Assert.Throws<FileLoadException>(() => pending.TryPublish());
            Assert.Contains("Cannot replace default assembly: Aix.Alc", error.Message);
            Assert.Same(current, Assemblies.Current);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task 同一登记并发发布只有一个成功_落选者不能再次发布()
    {
        using var registration = ProcessAssemblies.Register(Assemblies.FromFiles([]));
        var left = ProcessAssemblies.Prepare([Samples.B]);
        var right = ProcessAssemblies.Prepare([Samples.C]);
        var results = await Task.WhenAll(Task.Run(left.TryPublish), Task.Run(right.TryPublish));
        Assert.NotEqual(results[0], results[1]);
        Assert.Same(results[0] ? left.Assemblies : right.Assemblies, Assemblies.Current);
        Assert.False((results[0] ? right : left).TryPublish());
        Assert.Single(Assemblies.Current);
    }

    [Fact]
    public void 保留运行凭证和发布结果也能回收原集合及被替换的文件内容()
    {
        var (owner, published, original, entry) = Publish();
        using var registration = owner;
        for (var i = 0; i < 10 && (original.IsAlive || entry.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(original.IsAlive);
        Assert.False(entry.IsAlive);
        Assert.Same(published.Assemblies, Assemblies.Current);
        Assert.NotNull(Assemblies.Current.Get("SampleC"));
    }

    // 发布另一份 SampleC，退出原集合所在的方法后再观察回收结果。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IDisposable, ProcessAssemblies.Pending, WeakReference, WeakReference) Publish()
    {
        var old = Assemblies.FromFiles([Samples.C]);
        var owner = ProcessAssemblies.Register(old);
        var pending = ProcessAssemblies.Prepare([Samples.Cv2]);
        Assert.True(pending.TryPublish());
        return (owner, pending, new WeakReference(old), new WeakReference(old.Find("SampleC")));
    }
}
