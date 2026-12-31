using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证进程登记、发布竞争以及旧集合的释放。
public sealed class ProcessAssembliesTests
{
    [Fact]
    public async Task 普通集合操作不依赖进程登记也不改变当前版本()
    {
        if (await TestProcess.Fork(this)) return;
        var first = Assemblies.FromFiles([Samples.C]);
        var independent = first.Update([Samples.Cv2]);
        Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => Assemblies.Current).Message);
        Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Active).Message);

        ProcessAssemblies.Register(first);
        Assert.Contains("already initialized", Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Register(independent)).Message);
        _ = Assemblies.Scan([Path.GetDirectoryName(Samples.C)!]);
        _ = Assemblies.FromFiles([]);
        var other = first.Update([Samples.Cv2]);
        Assert.True(independent.Find("SampleC").SameContent(other.Find("SampleC")));
        Assert.Same(first, Assemblies.Current);
    }

    [Fact]
    public async Task 首次登记成功后只能发布更新_重复登记不能覆盖当前版本()
    {
        if (await TestProcess.Fork(this)) return;
        Assert.Throws<ArgumentNullException>(() => ProcessAssemblies.Register(null!));
        var first = Assemblies.FromFiles([Samples.C]);
        ProcessAssemblies.Register(first);
        Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Register(first));
        var next = ProcessAssemblies.Active.Prepare([Samples.Cv2]);
        Assert.True(next.TryPublish());
        Assert.Contains("already initialized", Assert.ThrowsAny<Exception>(() => ProcessAssemblies.Register(first)).Message);
        Assert.Same(next.Assemblies, Assemblies.Current);
        var last = ProcessAssemblies.Active.Prepare([]);
        Assert.True(last.TryPublish());
        Assert.Same(last.Assemblies, Assemblies.Current);
    }

    [Fact]
    public async Task 并发首次登记只有一个成功()
    {
        if (await TestProcess.Fork(this)) return;
        var candidates = new[] { Assemblies.FromFiles([Samples.B]), Assemblies.FromFiles([Samples.C]) };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = candidates.Select(async source =>
        {
            await start.Task;
            return Record.Exception(() => ProcessAssemblies.Register(source));
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(attempts);
        Assert.Contains("already initialized", Assert.Single(results.OfType<Exception>()).Message);
        Assert.Same(results[0] is null ? candidates[0] : candidates[1], Assemblies.Current);
    }

    [Fact]
    public async Task 枚举文件期间已有其他发布_内容相同也使旧准备结果失效()
    {
        if (await TestProcess.Fork(this)) return;
        var first = Assemblies.FromFiles([Samples.C]);
        ProcessAssemblies.Register(first);
        var winner = ProcessAssemblies.Active.Prepare([]);

        IEnumerable<string> Files()
        {
            Assert.True(winner.TryPublish());
            yield return Samples.Cv2;
        }

        var stale = ProcessAssemblies.Active.Prepare(Files());
        Assert.Same(first.Get("SampleC"), winner.Assemblies.Get("SampleC"));
        Assert.False(stale.TryPublish());
        Assert.False(winner.TryPublish());
        Assert.Same(winner.Assemblies, Assemblies.Current);
    }

    [Fact]
    public async Task 同一基准删除同一程序集_其他发布成功后旧请求不在新集合上重复删除()
    {
        if (await TestProcess.Fork(this)) return;
        ProcessAssemblies.Register(Assemblies.FromFiles([Samples.C]));
        var original = ProcessAssemblies.Active;
        var winner = original.Prepare([], ["SampleC"]);
        Assert.True(winner.TryPublish());

        var stale = original.Prepare([], ["SampleC"]);
        Assert.False(stale.TryValidate());
        Assert.False(stale.TryPublish());
        Assert.Same(winner.Assemblies, Assemblies.Current);
    }

    [Fact]
    public async Task 准备失败放弃或删除必要依赖都不影响当前集合()
    {
        if (await TestProcess.Fork(this)) return;
        var current = Assemblies.FromFiles([Samples.A, Samples.B]);
        ProcessAssemblies.Register(current);
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Active.Prepare([Samples.C, Samples.Cv2]));
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Active.Prepare([], ["SampleB"]).TryPublish());
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dll");
        Assert.Throws<FileNotFoundException>(() => ProcessAssemblies.Active.Prepare([missing]));
        _ = ProcessAssemblies.Active.Prepare([Samples.C]);
        Assert.Same(current, Assemblies.Current);
        Assert.Null(current.Get("SampleC"));
        Assert.NotNull(current.Get("SampleB"));
    }

    [Fact]
    public async Task 默认程序集不能删除()
    {
        if (await TestProcess.Fork(this)) return;
        var alc = typeof(Assemblies).Assembly.Location;
        var current = Assemblies.FromFiles([alc]);
        ProcessAssemblies.Register(current);
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Active.Prepare([], ["Aix.Alc"]).TryPublish());
        Assert.Same(current, Assemblies.Current);
    }

    [Fact]
    public async Task 默认程序集不能新增为私有文件()
    {
        if (await TestProcess.Fork(this)) return;
        var alc = typeof(Assemblies).Assembly.Location;
        var empty = Assemblies.FromFiles([]);
        ProcessAssemblies.Register(empty);
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Active.Prepare([alc]).TryPublish());
        Assert.Same(empty, Assemblies.Current);
    }

    [Fact]
    public async Task 默认程序集即使名称和模块编号不变也不能替换内容()
    {
        if (await TestProcess.Fork(this)) return;
        var file = typeof(Assemblies).Assembly.Location;
        var current = Assemblies.FromFiles([file]);
        ProcessAssemblies.Register(current);
        var dir = Directory.CreateTempSubdirectory("aix-default-");
        try
        {
            var copy = Path.Combine(dir.FullName, Path.GetFileName(file));
            File.Copy(file, copy);
            // 只改变文件末尾的内容，保留程序集身份和模块编号。
            using (var stream = File.Open(copy, FileMode.Append)) stream.WriteByte(1);
            var pending = ProcessAssemblies.Active.Prepare([copy]);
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
    public async Task 同一版本并发发布只有一个成功_落选者不能再次发布()
    {
        if (await TestProcess.Fork(this)) return;
        ProcessAssemblies.Register(Assemblies.FromFiles([]));
        var active = ProcessAssemblies.Active;
        var left = active.Prepare([Samples.B]);
        var right = active.Prepare([Samples.C]);
        var results = await Task.WhenAll(Task.Run(left.TryPublish), Task.Run(right.TryPublish));
        Assert.NotEqual(results[0], results[1]);
        Assert.Same(results[0] ? left.Assemblies : right.Assemblies, Assemblies.Current);
        Assert.False((results[0] ? right : left).TryPublish());
        Assert.Single(Assemblies.Current);
    }

    [Fact]
    public async Task 保留发布结果也能回收原集合及被替换的文件内容()
    {
        if (await TestProcess.Fork(this)) return;
        var (published, original, entry) = Publish();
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
    private static (ProcessAssemblies.Pending, WeakReference, WeakReference) Publish()
    {
        var old = Assemblies.FromFiles([Samples.C]);
        ProcessAssemblies.Register(old);
        var pending = ProcessAssemblies.Active.Prepare([Samples.Cv2]);
        Assert.True(pending.TryPublish());
        return (pending, new WeakReference(old), new WeakReference(old.Find("SampleC")));
    }
}
