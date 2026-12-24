using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 扫描时固定内容，创建上下文时选取根程序集和下行依赖，运行时再按需装载。
public class LoadTests
{
    public LoadTests()
    {
        Samples.RequireAll();
    }

    // 样例产物目录: SampleA 的输出里捎带着它引用的 SampleB(构建拷引用)
    private static string DirA => Path.GetDirectoryName(Samples.A)!;
    private static string DirB => Path.GetDirectoryName(Samples.B)!;
    private static string DirC => Path.GetDirectoryName(Samples.C)!;

    // 名册是进程级静态的，触碰的测试各自清场。
    [Fact]
    public void 装载_根和依赖共用可回收上下文_依赖不重装()
    {
        Metadata.Clear();
        try
        {
            Metadata.Scan([DirA]);
            using var context = ContextRegistry.CreateShared(nameof(LoadTests), Samples.A);
            var asmA = context.Require(Samples.A);
            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

            var asmB = context.Get("SampleB");
            Assert.NotNull(asmB);
            Assert.True(context.LoadContext.IsCollectible);
            Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmA));
            Assert.Same(context.LoadContext, AssemblyLoadContext.GetLoadContext(asmB));
            Assert.Same(asmA, context.Get("SampleA"));
            Assert.Same(asmB, context.Require(Path.Combine(DirA, "SampleB.dll")));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_下行依赖首次调用时才进来()
    {
        Metadata.Clear();
        try
        {
            // 扫描时已读入 B 的内容，但首次调用到 B 的代码才真正装载它。
            Metadata.Scan([DirA]);
            using var context = ContextRegistry.CreateShared(nameof(LoadTests), Samples.A);
            var asmA = context.Require(Samples.A);

            Assert.Null(context.Get("SampleB"));
            Assert.Same(asmA, context.Get("SampleA"));

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            Assert.NotNull(context.Get("SampleB"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_重复装载_返回本上下文里同一份()
    {
        Metadata.Clear();
        try
        {
            Metadata.Scan([DirC]);
            using var context = ContextRegistry.CreateShared(nameof(LoadTests), Samples.C);

            var first = context.Require(Samples.C);
            var second = context.Require(Samples.C);

            Assert.Same(first, second);
            Assert.Same(first, context.Get("SampleC"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_默认侧已占用的_走Default不进名册()
    {
        Metadata.Clear();
        try
        {
            const string name = "System.Runtime";
            var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
            var asm = Defaults.LoadAssembly(Defaults.FrameworkFile(name)!);

            Assert.Same(loaded, asm);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
            Assert.Null(Metadata.Get(name));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_没扫描过的文件_报元数据未登记()
    {
        // 先扫后装是约定: 没扫描登记过的文件(这里是真实存在的样例)不装, 直接报错
        Metadata.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => ContextRegistry.CreateShared(nameof(LoadTests), Samples.C));
            Assert.Contains("assembly metadata not loaded", e.Message);
            Assert.Null(Metadata.Get("SampleC"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_扫描后删除入口和依赖_指定快照仍能创建计划并延迟装载()
    {
        var dir = Directory.CreateTempSubdirectory("deleted-");
        Metadata.Clear();
        try
        {
            var file = Path.Combine(dir.FullName, "SampleA.dll");
            var dependency = Path.Combine(dir.FullName, "SampleB.dll");
            File.Copy(Samples.A, file);
            File.Copy(Samples.B, dependency);
            Metadata.Scan([dir.FullName]);
            var snapshot = AssemblyRegistry.Current;
            File.Delete(file);
            File.Delete(dependency);
            Metadata.Clear();

            Assert.Throws<FileLoadException>(() => AssemblyPlan.FromRoot(file));
            var plan = AssemblyPlan.FromSnapshot(snapshot, [file]);
            using var context = ContextRegistry.CreateShared(nameof(LoadTests), plan.ForEntry("SampleA"));
            var entry = context.Require(file);
            Assert.Null(context.Get("SampleB"));
            Assert.Equal("alpha-beta", InvokeUseBeta(entry));
            Assert.Same(context.Get("SampleB"), context.Require(dependency));
        }
        finally
        {
            Metadata.Clear();
            dir.Delete(true);
        }
    }

    [Fact]
    public void 装载_名册缺依赖_创建上下文时就报错()
    {
        var dir = Directory.CreateTempSubdirectory("only-a-");
        Metadata.Clear();
        try
        {
            var file = Path.Combine(dir.FullName, "SampleA.dll");
            File.Copy(Samples.A, file);
            Metadata.Scan([dir.FullName]);
            Assert.NotNull(Metadata.Get("SampleA"));
            Assert.Null(Metadata.Get("SampleB"));

            var e = Assert.ThrowsAny<Exception>(() => ContextRegistry.CreateShared(nameof(LoadTests), file));
            Assert.Contains("SampleB", e.Message);
        }
        finally
        {
            Metadata.Clear();
            dir.Delete(true);
        }
    }

    [Fact]
    public void 装载_互不相干的_各自就位()
    {
        Metadata.Clear();
        try
        {
            Metadata.Scan([DirB, DirC]);
            using var contextB = ContextRegistry.CreateShared("owner-b", Samples.B);
            using var contextC = ContextRegistry.CreateShared("owner-c", Samples.C);
            var asmB = contextB.Require(Samples.B);
            var asmC = contextC.Require(Samples.C);

            Assert.Same(asmB, contextB.Get("SampleB"));
            Assert.Null(contextB.Get("SampleC"));
            Assert.Same(asmC, contextC.Get("SampleC"));
            Assert.Null(contextC.Get("SampleB"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 登记_同一个程序集多份_内容相同也报错_问题一次报全_一份不登记()
    {
        // 一个程序集只能部署一份: 同一个 SampleB 放在两个目录里, 再改个文件名放一份, 内容全都一样, 照样报错,
        // 列出全部路径; 认的是程序集名不是文件名(改名藏不住)。同一次扫描里还有坏文件、一份 .NET 自带的
        // System.Net.Ping 的原样拷贝: 几类问题在一个报错里全部列出, 不用修一轮才看到下一个。
        // 有问题就一份都不登记: 0-ok 里的 SampleC 本身没问题, 而且排在最前面先被检查, 也不进名册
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
        Metadata.Clear();
        try
        {
            var problems = Assert.Throws<AssemblyScanException>(() => Metadata.Scan([root])).Problems;
            Assert.Contains(problems, p => p.Contains("assembly 'SampleB' is deployed more than once"));
            foreach (var file in new[] { a, b, renamed, bad, ping })
                Assert.Contains(problems, p => p.Contains(file));
            Assert.Contains(problems, p => p.Contains("provided by aix or .NET itself"));
            Assert.Empty(Metadata.Files());
        }
        finally
        {
            Metadata.Clear();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 登记_同名的一份已装进默认ALC_另一份照样算多份()
    {
        // 名字不在 TPA 清单里时, 其中一份已经装进默认 ALC(见 Samples.CInDefault)也不例外:
        // 别处还有一份同名的(这里是内容不同的 SampleCv2 产物), 照样按"部署了不止一份"报错, 两个路径都列出来
        var c = Samples.CInDefault;
        var dir = Path.Combine(TempDir.Create(), "dup-default-" + Guid.NewGuid().ToString("N"));
        var copy = Path.Combine(dir, "SampleC.dll");
        CopyTo(Samples.Cv2, copy);
        Metadata.Clear();
        try
        {
            var problems = Assert.Throws<AssemblyScanException>(() => Metadata.Scan([dir, Path.GetDirectoryName(c)!]))
                .Problems;
            Assert.Contains(problems, p => p.Contains("assembly 'SampleC' is deployed more than once"));
            Assert.Contains(problems, p => p.Contains(copy));
            Assert.Contains(problems, p => p.Contains(c, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Metadata.Clear();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 登记_名字属于NET自带的程序集_部署里另带的每份都报错()
    {
        // 名字在 TPA 清单里(挑 .NET 自带的 System.Net.Ping, 本进程别处用不到): 运行时按名字只会用 .NET 的那个文件,
        // 部署里另带的同名文件都是多余的。一份原样拷贝(内容相同)、一份现造的 99 版: 每份一行一起报出, 都不登记,
        // 每行带上 .NET 那个文件的路径。.NET 那个文件在框架目录里、不在扫描范围内, 也照样查得出来
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var root = Path.Combine(TempDir.Create(), "framework-copy-" + Guid.NewGuid().ToString("N"));
        var same = Path.Combine(root, "a", $"{name}.dll");
        var v99 = Path.Combine(root, "b", $"{name}.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(same)!);
        File.Copy(tpa, same, true);
        Fake(v99, name, new Version(99, 0, 0, 0));
        Metadata.Clear();
        try
        {
            var lines = Assert.Throws<AssemblyScanException>(() => Metadata.Scan([root])).Problems;
            Assert.Equal(2, lines.Count);
            Assert.Contains(lines, l => l.Contains(same) && l.Contains("provided by aix or .NET itself"));
            Assert.Contains(lines, l => l.Contains(v99) && l.Contains($"{name} 99.0.0.0"));
            Assert.All(lines, l => Assert.Contains(tpa, l, StringComparison.OrdinalIgnoreCase));

            // 不会按路径换成 .NET 那份: 没登记过的文件, 装载直接报错
            var e = Assert.ThrowsAny<Exception>(() => ContextRegistry.CreateShared(nameof(LoadTests), same));
            Assert.Contains("assembly metadata not loaded", e.Message);
        }
        finally
        {
            Metadata.Clear();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 临时装载_平台程序集和保留契约不能私有装载()
    {
        // 普通库可与默认上下文同名，但平台程序集和保留契约即使换个路径或内容也不能私有装载。
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var dir = Directory.CreateTempSubdirectory("framework-same-");
        try
        {
            var copy = Path.Combine(dir.FullName, "copy.dll");
            var contract = Path.Combine(dir.FullName, "Aix.Alc.dll");
            var fake = Path.Combine(dir.FullName, $"{name}.dll");
            File.Copy(tpa, copy);
            // 用空程序集，避免把缺少 Aix.Alc 的其他依赖误判成拒绝保留名。
            Fake(contract, "Aix.Alc", typeof(Metadata).Assembly.GetName().Version!);
            Fake(fake, name, AssemblyName.GetAssemblyName(tpa).Version!);
            foreach (var file in new[] { copy, contract, fake })
            {
                var e = Assert.ThrowsAny<Exception>(() =>
                {
                    var plan = AssemblyPlan.FromFiles([file]);
                    using var context = ContextRegistry.CreateTemporary(nameof(LoadTests), plan);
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
    public void 扫描_一个进程只做一次_再扫报错()
    {
        // 第二次调用直接报错；Clear 清空名册后可以重新扫。
        Metadata.Clear();
        try
        {
            Metadata.Scan([DirC]);
            var e = Assert.Throws<InvalidOperationException>(() => Metadata.Scan([DirC]));
            Assert.Contains("already been scanned", e.Message);

            Metadata.Clear();
            Assert.Single(Metadata.Scan([DirC]));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 登记_同一个目录给了两次_同一个文件不算多份()
    {
        // aix 所在目录和 basedir 可以是同一个目录, 写法也可能不同(带 ..; Windows 上还可能大小写不同):
        // 同一个文件从几个扫描目录都列到时只算一份, 不报错
        var full = Path.GetFullPath(DirC);
        string[] dirs = OperatingSystem.IsWindows() ? [DirC, full, full.ToUpperInvariant()] : [DirC, full];
        Metadata.Clear();
        try
        {
            var meta = Assert.Single(Metadata.Scan(dirs));
            Assert.Equal(Path.GetFullPath(Samples.C), meta.Dll, true);
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_子目录里的dll递归扫到()
    {
        // 部署目录按 libs/apps 分子目录放 dll: 递归扫, 不是只看根这一层。
        // 与 Aix.Cli 侧的递归测试分头钉: 那边钉命令发现(Discover), 这里钉登记侧(Metadata.Scan)
        var dir = Path.Combine(TempDir.Create(), "sub");
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        File.Copy(Samples.B, Path.Combine(dir, "apps", "SampleB.dll"), true);
        Metadata.Clear();
        try
        {
            Metadata.Scan([dir]);
            var files = Metadata.Files();
            Assert.Single(files);
            Assert.StartsWith(Path.Combine(dir, "apps"), files[0], StringComparison.OrdinalIgnoreCase);

            using var context = ContextRegistry.CreateShared(nameof(LoadTests), files[0]);
            var assembly = context.Require(files[0]);
            Assert.Same(assembly, context.Get("SampleB"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public async Task 登记_同名不同MVID并发_恰好一方不报错()
    {
        // 同名不同内容的两份(SampleC 与 SampleCv2 的产物)并发抢登记: 恰好一方不报错(入册的就是它),
        // 另一方报撞名。每轮钉的都是不变式: 成功恰好一份, 名册里就是成功那份。
        // 防的回归是登记拆成不在同一把锁里的"先查再插"两步: 两边交错时都"无声成功"。
        // 两边在屏障处对齐后各自读文件再登记, 读文件的耗时有抖动, 一轮里真撞上交错的机会很小:
        // 实测(登记换成不加锁的两步走)每轮约千分之二, 300 轮只有一半的运行抓得到, 3000 轮 10/10, 所以跑 3000 轮
        for (var round = 0; round < 3000; round++)
        {
            Metadata.Clear();
            try
            {
                using var start = new Barrier(2);
                var winners = (await Task.WhenAll(
                    Task.Run(() => TryRead(Samples.C, start)),
                    Task.Run(() => TryRead(Samples.Cv2, start)))).Where(w => w is not null).ToList();

                Assert.Single(winners);
                Assert.Same(winners[0], Metadata.Get("SampleC"));
            }
            finally
            {
                Metadata.Clear();
            }
        }
    }

    [Fact]
    public void 登记_同一个程序集换个路径再登记_内容相同也报错()
    {
        // 名册里一个程序集名只对应一个文件: 同一个 dll 拷到别处再登记(内容相同)也报错, 名册留原份;
        // 同一个文件再登记一次不算多份, 不报错
        var dir = Path.Combine(TempDir.Create(), "same");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "SampleC.dll");
        File.Copy(Samples.C, copy, true);
        Metadata.Clear();
        try
        {
            var first = Metadata.Read(Samples.C);
            Metadata.Read(Samples.C);

            var e = Assert.ThrowsAny<Exception>(() => Metadata.Read(copy));
            Assert.Contains("assembly 'SampleC' is deployed more than once", e.InnerException!.Message);
            Assert.Same(first, Metadata.Get("SampleC"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 登记_与名册撞名_报错留原份()
    {
        // 名册已有 SampleC, 再来一份同名不同内容的(SampleCv2 的产物, 在另一个路径): 报撞名, 名册留原份。
        // Scan 里同名的几份一起报出、一份不登记; 这里是单份登记, 名册里已有同名的就拒
        Metadata.Clear();
        try
        {
            var mine = Metadata.Read(Samples.C);

            var e = Assert.ThrowsAny<Exception>(() => Metadata.Read(Samples.Cv2));
            Assert.Contains("is deployed more than once", e.InnerException!.Message);

            Assert.Same(mine, Metadata.Get("SampleC"));
        }
        finally
        {
            Metadata.Clear();
        }
    }

    [Fact]
    public void 装载_扫描后文件被同名新版本替换_独立计划读新版但不改变名册()
    {
        var dir = Directory.CreateTempSubdirectory("swap-");
        Metadata.Clear();
        try
        {
            var file = Path.Combine(dir.FullName, "SampleC.dll");
            File.Copy(Samples.C, file);
            var original = Assert.Single(Metadata.Scan([dir.FullName]));
            File.Copy(Samples.Cv2, file, true);
            var next = AssemblyPlan.FromFiles([file]);
            Assert.Same(original, AssemblyRegistry.Current.Get("SampleC"));
            using var current = ContextRegistry.CreateShared(nameof(LoadTests), file);
            using var candidate = ContextRegistry.CreateTemporary(nameof(LoadTests), next);
            File.Delete(file);

            Assert.Equal(original.Guid, current.Require(file).ManifestModule.ModuleVersionId);
            Assert.Equal(Metadata.Read(Samples.Cv2, false).Guid, candidate.Require(file).ManifestModule.ModuleVersionId);
        }
        finally
        {
            Metadata.Clear();
            dir.Delete(true);
        }
    }

    // 抢登记: 两边在 start 处对齐后读文件并登记; 成功返回那份 meta, 撞名返回 null。
    // 输法只认撞名这一种, 别的错照抛, 让测试红在真原因上
    private static Metadata? TryRead(string file, Barrier start)
    {
        start.SignalAndWait();
        try
        {
            return Metadata.Read(file);
        }
        catch (Exception e) when (e.InnerException?.Message.Contains("is deployed more than once") == true)
        {
            return null;
        }
    }

    // 拷一份到 file, 所在目录没有就先建
    private static void CopyTo(string source, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.Copy(source, file, true);
    }

    // 现造一个只有名字和版本的空程序集(内容和任何现成的都不同), 写到 file
    private static void Fake(string file, string name, Version version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var builder =
            new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
        builder.DefineDynamicModule(name);
        builder.Save(file);
    }

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发"懒路由"的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }
}
