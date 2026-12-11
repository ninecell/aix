using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Assemblies.Require: 按需把 dll 装进各自的 ALC, 依赖在首次使用时经 Load 回调懒路由进现役表;
// Default ALC 已占用的文件交给 Default 侧。热更(Reload)拆掉待重做, 相关测试回归时再写
// 先 Metadata.Scan 登记名册再 Require 是约定(Aix.Run 这么走; Booter 装的也是入口扫过的), 测试同样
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

    // 名册与现役表都是进程级静态的, 触碰的测试各自清场(Clear + try/finally), 不清会串到别的测试
    [Fact]
    public void 装载_每个dll一个ALC_依赖懒路由不重装()
    {
        Assemblies.Clear();
        try
        {
            Metadata.Scan([DirA]);
            var asmA = Assemblies.Require(Samples.A);

            // 真装载到位: A 调 B 触发懒路由(运行期解析走名册) 通
            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

            var alcA = AssemblyLoadContext.GetLoadContext(asmA)!;
            var asmB = Assemblies.Get("SampleB");
            var alcB = AssemblyLoadContext.GetLoadContext(asmB!)!;
            Assert.NotSame(alcA, alcB);
            Assert.True(alcA.IsCollectible);
            // ALC 名字就是程序集名(样例里恰与文件名相同), 排查问题时能在诊断里认出来
            Assert.Equal("SampleA", alcA.Name);
            // 各自 ALC 里只有自己: B 解析到名册那份, 不在 A 的 ALC 里装第二份
            Assert.Single(alcA.Assemblies);
            Assert.Single(alcB.Assemblies);
            // B 是 A 首次调用时装进现役表的那份, 之后再有人要(名册登记的是 DirA 里那个文件)还是它
            Assert.Same(asmB, Assemblies.Require(Path.Combine(DirA, "SampleB.dll")));

            // 现役表: 两件都在
            Assert.Same(asmA, Assemblies.Get("SampleA"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_下行依赖首次调用时才进来()
    {
        Assemblies.Clear();
        try
        {
            // 只 Require SampleA 一个: 它引用的 SampleB 不随之装载;
            // 首次真正调用到 B 的代码, 运行期解析才经 Load 回调把它带进现役表
            Metadata.Scan([DirA]);
            var asmA = Assemblies.Require(Samples.A);

            Assert.Null(Assemblies.Get("SampleB"));
            Assert.NotNull(Assemblies.Get("SampleA"));

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            Assert.NotNull(Assemblies.Get("SampleB"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_重复装载_返回现役表里同一份()
    {
        Assemblies.Clear();
        try
        {
            // Require 幂等: 重复调用返回现役那份, 不装第二份(同名装两份 = 同一类型两套身份);
            // 换版/新增 dll 的正门是后续回归的热更(Reload)
            Metadata.Scan([DirC]);

            var first = Assemblies.Require(Samples.C);
            var second = Assemblies.Require(Samples.C);

            Assert.Same(first, second);
            Assert.Same(first, Assemblies.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_默认侧已占用的_走Default不进名册()
    {
        // xunit.core.dll 就在测试进程目录里, 文件归 Default ALC 一侧:
        // 交给 Default 装载(返回它已有的那份), 名册和现役表都不收(收了就是同一类型两套身份)
        Assemblies.Clear();
        try
        {
            var xunit = Path.Combine(AppContext.BaseDirectory, "xunit.core.dll");
            // 先把 Default 已装的那份拿在手里: "走Default"钉的就是返回它, 不是另装的新份
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "xunit.core");
            var asm = Assemblies.Require(xunit);

            Assert.Same(loaded, asm);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
            Assert.Null(Assemblies.Get("xunit.core"));
            Assert.Null(Metadata.Get("xunit.core"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_没扫描过的文件_报元数据未登记()
    {
        // 先扫后装是约定: 没扫描登记过的文件(这里是真实存在的样例)不装, 直接报错
        Assemblies.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => Assemblies.Require(Samples.C));
            Assert.Contains("assembly metadata not loaded", e.Message);
            Assert.Null(Assemblies.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_扫描后文件被删_打开即报错()
    {
        // 扫描登记过, 装载前文件没了: 打开文件就炸, 原生异常直穿(IOException 家族)。
        // 扫描后还要删文件: 另起带 GUID 的目录, 不和同一分钟里别的测试进程共用
        var dir = Path.Combine(TempDir.Create(), "deleted-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "SampleC.dll");
        File.Copy(Samples.C, file, true);
        Assemblies.Clear();
        try
        {
            Metadata.Scan([dir]);
            File.Delete(file);

            Assert.ThrowsAny<IOException>(() => Assemblies.Require(file));
            Assert.Null(Assemblies.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 装载_缺依赖_装载通过首次使用时报FileNotFound()
    {
        Assemblies.Clear();
        try
        {
            // 只把 SampleA 拷进一个空目录再扫: 名册里没有 SampleB, Default 侧也没有,
            // Require 本身能过(装载零解析), 首次调用到 B 的代码才以 FileNotFound 炸出——
            // 这是懒装的代价, 诊断离装载现场远了
            var dir = Path.Combine(TempDir.Create(), "only-a");
            Directory.CreateDirectory(dir);
            File.Copy(Samples.A, Path.Combine(dir, "SampleA.dll"), true);
            Metadata.Scan([dir]);
            // 前提钉住: 扫描确实登记了 SampleA(区分"没登记"与"解析落空"两条失败路)
            Assert.NotNull(Metadata.Get("SampleA"));

            var asmA = Assemblies.Require(Path.Combine(dir, "SampleA.dll"));
            var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
            Assert.IsType<FileNotFoundException>(e.InnerException);
            Assert.Contains("SampleB", e.InnerException!.Message);
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_互不相干的_各自就位()
    {
        Assemblies.Clear();
        try
        {
            Metadata.Scan([DirB, DirC]);
            var asmB = Assemblies.Require(Samples.B);
            var asmC = Assemblies.Require(Samples.C);

            // 各进各的 ALC, 现役表按名字都查得到
            Assert.NotSame(AssemblyLoadContext.GetLoadContext(asmB), AssemblyLoadContext.GetLoadContext(asmC));
            Assert.Same(asmB, Assemblies.Get("SampleB"));
            Assert.Same(asmC, Assemblies.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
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
        Assemblies.Clear();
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
            Assemblies.Clear();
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
        Assemblies.Clear();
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
            Assemblies.Clear();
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
        Assemblies.Clear();
        try
        {
            var lines = Assert.Throws<AssemblyScanException>(() => Metadata.Scan([root])).Problems;
            Assert.Equal(2, lines.Count);
            Assert.Contains(lines, l => l.Contains(same) && l.Contains("provided by aix or .NET itself"));
            Assert.Contains(lines, l => l.Contains(v99) && l.Contains($"{name} 99.0.0.0"));
            Assert.All(lines, l => Assert.Contains(tpa, l, StringComparison.OrdinalIgnoreCase));

            // 不会按路径换成 .NET 那份: 没登记过的文件, 装载直接报错
            var e = Assert.ThrowsAny<Exception>(() => Assemblies.Require(same));
            Assert.Contains("assembly metadata not loaded", e.Message);
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 临时装载_aix或NET自己的程序集_一律报错()
    {
        // 临时装载是热更的第一步, aix 自己和 .NET 自带的程序集不能热更: 不管是那个文件本身(TPA 里的、已装进默认 ALC 的),
        // 还是别处的同名文件(这里现造一份版本相同、内容不同的), 都直接报错, 不拿默认 ALC 里的那份顶替
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var fake = Path.Combine(TempDir.Create(), "framework-same-" + Guid.NewGuid().ToString("N"), $"{name}.dll");
        Fake(fake, name, AssemblyName.GetAssemblyName(tpa).Version!);
        try
        {
            foreach (var file in new[] { tpa, Samples.CInDefault, fake })
            {
                var e = Assert.ThrowsAny<Exception>(() => Assemblies.Load(file));
                Assert.Contains("part of aix or .NET itself", e.Message);
            }
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(fake)!, true);
        }
    }

    [Fact]
    public void 扫描_一个进程只做一次_再扫报错()
    {
        // 扫描只在启动时做一次(热更走 Assemblies.Load, 不重新扫描): 第二次调用直接报错; Clear(测试隔离)后可以重新扫
        Assemblies.Clear();
        try
        {
            Metadata.Scan([DirC]);
            var e = Assert.Throws<InvalidOperationException>(() => Metadata.Scan([DirC]));
            Assert.Contains("already been scanned", e.Message);

            Assemblies.Clear();
            Assert.Single(Metadata.Scan([DirC]));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 登记_同一个目录给了两次_同一个文件不算多份()
    {
        // aix 所在目录和 basedir 可以是同一个目录, 写法也可能不同(带 ..; Windows 上还可能大小写不同):
        // 同一个文件从几个扫描目录都列到时只算一份, 不报错
        var full = Path.GetFullPath(DirC);
        string[] dirs = OperatingSystem.IsWindows() ? [DirC, full, full.ToUpperInvariant()] : [DirC, full];
        Assemblies.Clear();
        try
        {
            var meta = Assert.Single(Metadata.Scan(dirs));
            Assert.Equal(Path.GetFullPath(Samples.C), meta.Dll, true);
        }
        finally
        {
            Assemblies.Clear();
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
        Assemblies.Clear();
        try
        {
            Metadata.Scan([dir]);
            var files = Metadata.Files();
            Assert.Single(files);
            Assert.StartsWith(Path.Combine(dir, "apps"), files[0], StringComparison.OrdinalIgnoreCase);

            Assemblies.Require(files[0]);
            Assert.NotNull(Assemblies.Get("SampleB"));
        }
        finally
        {
            Assemblies.Clear();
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
            Assemblies.Clear();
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
                Assemblies.Clear();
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
        Assemblies.Clear();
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
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 登记_与名册撞名_报错留原份()
    {
        // 名册已有 SampleC, 再来一份同名不同内容的(SampleCv2 的产物, 在另一个路径): 报撞名, 名册留原份。
        // Scan 里同名的几份一起报出、一份不登记; 这里是单份登记, 名册里已有同名的就拒
        Assemblies.Clear();
        try
        {
            var mine = Metadata.Read(Samples.C);

            var e = Assert.ThrowsAny<Exception>(() => Metadata.Read(Samples.Cv2));
            Assert.Contains("is deployed more than once", e.InnerException!.Message);

            Assert.Same(mine, Metadata.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 装载_装进来的字节与名册对不上_报错()
    {
        // 扫描之后文件被换(名册记旧 MVID, 磁盘是新字节) = 新旧两版混进同一进程的口子。
        // 拷一份 SampleC 进临时目录扫描登记, 再用同名不同内容的 SampleCv2 产物盖掉,
        // Require 读磁盘字节对 MVID, 必须拦下。
        // 扫描后还要改文件: 另起带 GUID 的目录, 不和同一分钟里别的测试进程共用
        var dir = Path.Combine(TempDir.Create(), "swap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "SampleC.dll");
        File.Copy(Samples.C, file, true);
        Assemblies.Clear();
        try
        {
            Metadata.Scan([dir]);
            File.Copy(Samples.Cv2, file, true);

            var e = Assert.ThrowsAny<Exception>(() => Assemblies.Require(file));
            Assert.Contains("assembly file changed", e.Message);
            // 拦下后不进现役表
            Assert.Null(Assemblies.Get("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(dir, true);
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
