using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 验证目录扫描、部署冲突检查和程序集按需加载。
public class LoadTests
{
    public LoadTests()
    {
        Samples.RequireAll();
    }

    // SampleA 的输出目录，其中也包含构建时复制的 SampleB。
    private static string DirA => Path.GetDirectoryName(Samples.A)!;
    private static string DirB => Path.GetDirectoryName(Samples.B)!;
    private static string DirC => Path.GetDirectoryName(Samples.C)!;

    [Fact]
    public void 装载_根和依赖共用可回收上下文_依赖不重装()
    {
        var assemblies = Assemblies.Scan([DirA]);
        using var context = assemblies.CreateContext(nameof(LoadTests), "SampleA");
        var asmA = context.Require("SampleA");
        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

        var asmB = context.Get("SampleB");
        Assert.NotNull(asmB);
        Assert.True(context.LoadContext.IsCollectible);
        Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmA));
        Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmB));
        Assert.Same(asmA, context.Get("SampleA"));
        Assert.Same(asmB, context.RequireFile(Path.Combine(DirA, "SampleB.dll")));
    }

    [Fact]
    public void 装载_下行依赖首次调用时才进来()
    {
        // 扫描已保存 SampleB 的文件内容，首次调用时才加载它。
        var assemblies = Assemblies.Scan([DirA]);
        using var context = assemblies.CreateContext(nameof(LoadTests), "SampleA");
        var asmA = context.Require("SampleA");

        Assert.Null(context.Get("SampleB"));
        Assert.Same(asmA, context.Get("SampleA"));

        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
        Assert.NotNull(context.Get("SampleB"));
    }

    [Fact]
    public void 装载_重复装载_返回本上下文里同一份()
    {
        var assemblies = Assemblies.Scan([DirC]);
        using var context = assemblies.CreateContext(nameof(LoadTests), "SampleC");

        var first = context.Require("SampleC");
        var second = context.Require("SampleC");

        Assert.Same(first, second);
        Assert.Same(first, context.Get("SampleC"));
    }

    [Fact]
    public void 装载_默认侧已占用的_返回默认上下文中的实例()
    {
        const string name = "System.Runtime";
        var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
        var asm = Defaults.LoadAssembly(Defaults.FrameworkFile(name)!);

        Assert.Same(loaded, asm);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
    }

    [Fact]
    public void 装载_没扫描过的文件_报元数据未登记()
    {
        var assemblies = Assemblies.FromFiles([Samples.Cv2]);
        var e = Assert.Throws<FileLoadException>(() => AssemblyPlan.FromSnapshot(assemblies, [Samples.C]));
        Assert.Contains("assembly metadata not loaded", e.Message);
        Assert.Null(assemblies.GetByFile(Samples.C));
        Assert.Throws<FileLoadException>(() => assemblies.CreateContext(nameof(LoadTests), "SampleB"));
        using var context = assemblies.CreateContext(nameof(LoadTests), "SampleC");
        Assert.Throws<FileLoadException>(() => context.RequireFile(Samples.C));
        Assert.Equal(AssemblyImage.Read(Samples.Cv2).Mvid, context.Require("SampleC").ManifestModule.ModuleVersionId);
    }

    [Fact]
    public void 装载_扫描后删除入口和依赖_指定快照仍能创建计划并延迟装载()
    {
        var dir = Directory.CreateTempSubdirectory("deleted-");
        try
        {
            var file = Path.Combine(dir.FullName, "SampleA.dll");
            var dependency = Path.Combine(dir.FullName, "SampleB.dll");
            File.Copy(Samples.A, file);
            File.Copy(Samples.B, dependency);
            var snapshot = Assemblies.Scan([dir.FullName]);
            File.Delete(file);
            File.Delete(dependency);

            var empty = Assemblies.Scan([dir.FullName]);
            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromSnapshot(empty, [file]));
            var plan = snapshot.Plan("SampleA");
            using var context = plan.CreateContext(nameof(LoadTests));
            var entry = context.RequireFile(file);
            Assert.Null(context.Get("SampleB"));
            Assert.Equal("alpha-beta", InvokeUseBeta(entry));
            Assert.Same(context.Get("SampleB"), context.RequireFile(dependency));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void 装载_名册缺依赖_创建上下文时就报错()
    {
        var dir = Directory.CreateTempSubdirectory("only-a-");
        try
        {
            var file = Path.Combine(dir.FullName, "SampleA.dll");
            File.Copy(Samples.A, file);
            var registry = Assemblies.Scan([dir.FullName]);
            Assert.NotNull(registry.Get("SampleA"));
            Assert.Null(registry.Get("SampleB"));

            var e = Assert.Throws<FileLoadException>(() => registry.CreateContext(nameof(LoadTests), "SampleA"));
            Assert.Contains("SampleB", e.Message);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void 装载_互不相干的_各自就位()
    {
        var assemblies = Assemblies.Scan([DirB, DirC]);
        using var contextB = assemblies.CreateContext("owner-b", "SampleB");
        using var contextC = assemblies.CreateContext("owner-c", "SampleC");
        var asmB = contextB.Require("SampleB");
        var asmC = contextC.Require("SampleC");

        Assert.Same(asmB, contextB.Get("SampleB"));
        Assert.Null(contextB.Get("SampleC"));
        Assert.Same(asmC, contextC.Get("SampleC"));
        Assert.Null(contextC.Get("SampleB"));
    }

    [Fact]
    public void 登记_同一个程序集多份_内容相同也报错_问题一次报全()
    {
        // 同时放入同名副本、坏文件和平台程序集副本，验证扫描一次就能列出全部错误。
        // 即使副本改过文件名，也要报告实际冲突的路径。
        var root = Path.Combine(TempDir.Create(), "problems-" + Guid.NewGuid().ToString("N"));
        var a = Path.Combine(root, "a", "SampleB.dll");
        var b = Path.Combine(root, "b", "SampleB.dll");
        var renamed = Path.Combine(root, "b", "Renamed.dll");
        var bad = Path.Combine(root, "c", "bad.dll");
        var ping = Path.Combine(root, "c", "System.Net.Ping.dll");
        CopyTo(Samples.C, Path.Combine(root, "0-ok", "SampleC.dll"));
        foreach (var file in new[] { a, b, renamed }) CopyTo(Samples.B, file);
        CopyTo(Defaults.FrameworkFile("System.Net.Ping")!, ping);
        File.WriteAllText(bad, "not a managed dll");
        try
        {
            var problems = Assert.Throws<AlcException>(() => Assemblies.Scan([root])).Problems;
            Assert.Equal(3, problems.Count);
            var conflict = Assert.Single(problems, p => p.Contains("assembly 'SampleB' is deployed more than once"));
            foreach (var file in new[] { a, b, renamed }) Assert.Contains(file, conflict);
            Assert.Contains(problems, p => p.Contains(bad));
            Assert.Contains(problems, p => p.Contains(ping));
            Assert.Contains(problems, p => p.Contains("provided by aix or .NET itself"));
            Assert.DoesNotContain(problems, p => p.Contains("SampleC.dll"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 扫描_不同文件名和版本按声明名忽略大小写分组_每个重名只报告一次()
    {
        var dir = Directory.CreateTempSubdirectory("assembly-conflicts-");
        try
        {
            var files = Enumerable.Range(1, 5).Select(i => Path.Combine(dir.FullName, $"{i}.dll")).ToArray();
            string[] names = ["First", "Second", "SECOND", "first", "FIRST"];
            for (var i = 0; i < files.Length; i++) Fake(files[i], names[i], new Version(i + 1, 0, 0, 0));

            var problems = Assert.Throws<AlcException>(() => Assemblies.Scan([dir.FullName])).Problems;
            Assert.Equal(2, problems.Count);
            Assert.Contains($"assembly 'First' is deployed more than once: '{files[0]}', '{files[3]}', '{files[4]}'", problems);
            Assert.Contains($"assembly 'Second' is deployed more than once: '{files[1]}', '{files[2]}'", problems);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void 登记_同名的一份已装进默认ALC_另一份照样算多份()
    {
        // 即使一份 SampleC 已经加载到默认环境，也要报告另一目录中的同名副本。
        var c = Samples.CInDefault;
        var dir = Path.Combine(TempDir.Create(), "dup-default-" + Guid.NewGuid().ToString("N"));
        var copy = Path.Combine(dir, "SampleC.dll");
        CopyTo(Samples.Cv2, copy);
        try
        {
            var problems = Assert.Throws<AlcException>(() => Assemblies.Scan([dir, Path.GetDirectoryName(c)!]))
                .Problems;
            Assert.Contains(problems, p => p.Contains("assembly 'SampleC' is deployed more than once"));
            Assert.Contains(problems, p => p.Contains(copy));
            Assert.Contains(problems, p => p.Contains(c, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_框架原件与副本同时存在时只报告副本_与目录顺序无关()
    {
        var original = typeof(Assemblies).Assembly.Location;
        var dir = Directory.CreateTempSubdirectory("framework-order-");
        try
        {
            var copy = Path.Combine(dir.FullName, "Renamed.dll");
            File.Copy(original, copy);
            var dirs = new[] { AppContext.BaseDirectory, dir.FullName };
            var error = Assert.Single(Assert.Throws<AlcException>(() => Assemblies.Scan(dirs)).Problems);
            Assert.Contains(copy, error);
            Assert.Contains(original, error, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("provided by aix or .NET itself", error);
            Array.Reverse(dirs);
            Assert.Equal(error, Assert.Single(Assert.Throws<AlcException>(() => Assemblies.Scan(dirs)).Problems));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void 登记_名字属于NET自带的程序集_部署里另带的每份都报错()
    {
        // 同时放入平台程序集的原样副本和高版本副本。两条错误都应指出运行时提供的文件路径。
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var root = Path.Combine(TempDir.Create(), "framework-copy-" + Guid.NewGuid().ToString("N"));
        var same = Path.Combine(root, "a", $"{name}.dll");
        var v99 = Path.Combine(root, "b", $"{name}.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(same)!);
        File.Copy(tpa, same, true);
        Fake(v99, name, new Version(99, 0, 0, 0));
        try
        {
            var lines = Assert.Throws<AlcException>(() => Assemblies.Scan([root])).Problems;
            Assert.Equal(2, lines.Count);
            Assert.Contains(lines, l => l.Contains(same) && l.Contains("provided by aix or .NET itself"));
            Assert.Contains(lines, l => l.Contains(v99) && l.Contains($"{name} 99.0.0.0"));
            Assert.All(lines, l => Assert.Contains(tpa, l, StringComparison.OrdinalIgnoreCase));

            // 只提供了平台原件，不能用另一个目录的副本路径创建装载计划。
            var assemblies = Assemblies.FromFiles([tpa]);
            var e = Assert.Throws<FileLoadException>(() => AssemblyPlan.FromSnapshot(assemblies, [same]));
            Assert.Contains("assembly metadata not loaded", e.Message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 临时装载_平台程序集和保留契约不能私有装载()
    {
        // 平台程序集和装载器的基础程序集不能通过改名或换路径变成私有依赖。
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var dir = Directory.CreateTempSubdirectory("framework-same-");
        try
        {
            var copy = Path.Combine(dir.FullName, "copy.dll");
            var contract = Path.Combine(dir.FullName, "Aix.Alc.dll");
            var fake = Path.Combine(dir.FullName, $"{name}.dll");
            File.Copy(tpa, copy);
            // 使用没有其他依赖的空程序集，确保失败原因是名称被占用。
            Fake(contract, "Aix.Alc", typeof(AssemblyImage).Assembly.GetName().Version!);
            Fake(fake, name, AssemblyName.GetAssemblyName(tpa).Version!);
            foreach (var file in new[] { copy, contract, fake })
            {
                var e = Assert.ThrowsAny<Exception>(() =>
                {
                    var plan = AssemblyPlan.FromFiles([file]);
                    using var context = plan.CreateContext(nameof(LoadTests));
                });
                Assert.Contains(AssemblyName.GetAssemblyName(file).Name!, e.Message);
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void 登记_同一个目录给了两次_同一个文件不算多份()
    {
        // 同一目录可以有多种路径写法，不能把同一个文件算成多份。
        var full = Path.GetFullPath(DirC);
        string[] dirs = OperatingSystem.IsWindows() ? [DirC, full, full.ToUpperInvariant()] : [DirC, full];
        var image = Assert.Single(Assemblies.Scan(dirs));
        Assert.Equal(Path.GetFullPath(Samples.C), image.Dll, true);
    }

    [Fact]
    public void 装载_子目录里的dll递归扫到()
    {
        // 这里验证扫描是否包含子目录，命令发现另有测试。
        var dir = Path.Combine(TempDir.Create(), "sub");
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        File.Copy(Samples.B, Path.Combine(dir, "apps", "SampleB.dll"), true);
        var registry = Assemblies.Scan([dir]);
        var file = Assert.Single(registry).Dll;
        Assert.StartsWith(Path.Combine(dir, "apps"), file, StringComparison.OrdinalIgnoreCase);

        using var context = registry.CreateContext(nameof(LoadTests), "SampleB");
        var assembly = context.RequireFile(file);
        Assert.Same(assembly, context.Get("SampleB"));
    }

    [Fact]
    public void 装载_扫描后文件被同名新版本替换_独立计划读新版但不改变名册()
    {
        var dir = Directory.CreateTempSubdirectory("swap-");
        try
        {
            var file = Path.Combine(dir.FullName, "SampleC.dll");
            File.Copy(Samples.C, file);
            var assemblies = Assemblies.Scan([dir.FullName]);
            var original = Assert.Single(assemblies);
            File.Copy(Samples.Cv2, file, true);
            var next = AssemblyPlan.FromFiles([file]);
            Assert.Same(original, assemblies.Get("SampleC"));
            using var current = assemblies.CreateContext(nameof(LoadTests), "SampleC");
            using var candidate = next.CreateContext(nameof(LoadTests));
            File.Delete(file);

            Assert.Equal(original.Mvid, current.RequireFile(file).ManifestModule.ModuleVersionId);
            Assert.Equal(AssemblyImage.Read(Samples.Cv2).Mvid, candidate.RequireFile(file).ManifestModule.ModuleVersionId);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    // 将样例复制到指定路径，必要时先创建目录。
    private static void CopyTo(string source, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.Copy(source, file, true);
    }

    // 生成指定名称和版本的空程序集，用于模拟同名文件。
    private static void Fake(string file, string name, Version version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var builder =
            new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
        builder.DefineDynamicModule(name);
        builder.Save(file);
    }

    // 调用 SampleA 的 UseBeta，触发对 SampleB 的首次解析。
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }
}
