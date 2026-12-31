using Xunit;

namespace Aix.Alc.Tests;

// 从文件变更和实际绑定两方面检查入口是否需要重建。
public sealed class AssemblyChangesTests
{
    [Fact]
    public void 多个起点共用查询_去重并排除全部起点()
    {
        var files = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);
        Assert.Same(files.Get("SampleA"), Assert.Single(files.Dependents(["SampleB", "sampleb", "SampleC"], true)));
        Assert.Same(files.Get("SampleB"), Assert.Single(files.Dependencies(["SampleA", "SampleC"], false)));
        Assert.Empty(files.Dependents(["SampleB", "SampleA"], true));
        Assert.Empty(files.Dependencies(["SampleB", "SampleA"], true));
        Assert.Empty(files.Dependents([], true));
        Assert.Throws<FileLoadException>(() => files.Dependents(["SampleA", "Missing"], true));
    }

    [Fact]
    public async Task 新增删除和修改均计入影响范围_上行依赖分别从新旧集合查找()
    {
        if (await TestProcess.Fork(this)) return;
        ProcessAssemblies.Register(Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]));
        var removed = ProcessAssemblies.Active.Prepare([Samples.Cv2], ["SampleB"]);
        Assert.Equal("SampleB", Assert.Single(removed.Changes.Removed));
        Assert.Equal("SampleC", Assert.Single(removed.Changes.Modified));
        Assert.True(removed.Changes.Affected.SetEquals(["SampleA", "SampleB", "SampleC"]));
        Assert.Throws<FileLoadException>(() => removed.TryPublish());
        var added = new AssemblyChanges(removed.Assemblies, Assemblies.Current);
        Assert.Equal("SampleB", Assert.Single(added.Added));
        Assert.True(added.Affected.SetEquals(["samplea", "SampleB", "SampleC"]));
        Assert.Empty(ProcessAssemblies.Active.Prepare([Samples.C]).Changes.Affected);
    }

    [Fact]
    public async Task 相同内容换路径无需重建_保留模块标识改字节仍需重建()
    {
        if (await TestProcess.Fork(this)) return;
        var initial = Assemblies.FromFiles([Samples.A, Samples.B]);
        ProcessAssemblies.Register(initial);
        var dir = Directory.CreateTempSubdirectory("aix-diff-");
        try
        {
            var file = Path.Combine(dir.FullName, "moved.dll");
            File.Copy(Samples.B, file);
            var moved = ProcessAssemblies.Active.Prepare([file]);
            Assert.Equal("SampleB", Assert.Single(moved.Changes.Relocated));
            Assert.Empty(moved.Changes.Affected);
            var original = initial.Plan("SampleA");
            Assert.True(original.IsEquivalentTo(moved.Assemblies.Plan("SampleA")));
            Assert.True(moved.TryPublish());
            using (var stream = File.Open(file, FileMode.Append)) stream.WriteByte(1);
            var changed = ProcessAssemblies.Active.Prepare([file]);
            Assert.Equal(initial.Get("SampleB"), changed.Assemblies.Get("SampleB"));
            Assert.Equal("SampleB", Assert.Single(changed.Changes.Modified));
            Assert.True(changed.Changes.Affected.SetEquals(["SampleA", "SampleB"]));
            Assert.False(original.IsEquivalentTo(changed.Assemblies.Plan("SampleA")));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void 只比较实际使用的导出_同一份映像换提供方也不能复用()
    {
        var files = Assemblies.FromFiles([Samples.A, Samples.B, Samples.C]);
        using var left = files.CreateContext("first", "SampleB");
        using var right = files.CreateContext("second", "SampleB");
        var first = files.Plan("SampleA", left.Export("SampleB"));
        var second = files.Plan("SampleA", right.Export("SampleB"));
        Assert.False(first.IsEquivalentTo(second));
        Assert.False(first.IsEquivalentTo(files.Plan("SampleA")));
        Assert.True(first.IsEquivalentTo(files.Plan("samplea", left.Export("SampleB"))));
        Assert.True(files.Plan("SampleC", left.Export("SampleB")).IsEquivalentTo(files.Plan("SampleC")));
        Assert.Equal(0, left.Snapshot().ActiveAccesses);
    }
}
