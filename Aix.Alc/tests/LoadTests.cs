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
            Assert.Null(Metadata.GetMeta("xunit.core"));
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
            Assert.NotNull(Metadata.GetMeta("SampleA"));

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
    public void 装载_同名两份拷贝_名册只认文件名对得上的那份()
    {
        // 同一程序集复制成两个文件名进同一目录: 名册按程序集名登记, 内容相同只认一份, 不报错也不装两份。
        // 认哪份不看目录枚举顺序: 文件名就是"程序集名.dll"的那份优先(Renamed.dll 按路径序排在前面也不选它)
        var dir = Path.Combine(TempDir.Create(), "dup");
        Directory.CreateDirectory(dir);
        File.Copy(Samples.B, Path.Combine(dir, "SampleB.dll"), true);
        File.Copy(Samples.B, Path.Combine(dir, "Renamed.dll"), true);
        Assemblies.Clear();
        try
        {
            Metadata.Scan([dir]);
            var files = Metadata.Files();
            Assert.Equal(Path.Combine(dir, "SampleB.dll"), Assert.Single(files), ignoreCase: true);

            Assemblies.Require(files[0]);
            Assert.NotNull(Assemblies.Get("SampleB"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 登记_同名几份里有归默认ALC的_登记它不算歧义()
    {
        // 同名的几份里有一份归默认 ALC(装进默认 ALC 的 SampleC 拷贝, 见 Samples.CInDefault): 登记它。
        // 运行时按名字解析只会用到它, 同名的别的文件(这里是内容不同的 SampleCv2 产物)轮不到, 不算歧义;
        // SampleCv2 所在目录排在扫描目录的前面: 登记哪份不看扫描先后
        var c = Samples.CInDefault;
        var dir = Path.Combine(TempDir.Create(), "shadowed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(Samples.Cv2, Path.Combine(dir, "SampleC.dll"), true);
        Assemblies.Clear();
        try
        {
            var result = Metadata.Scan([dir, Path.GetDirectoryName(c)!]);

            var meta = Assert.Single(result.Metas);
            Assert.Equal(c, meta.Dll, ignoreCase: true);
            Assert.Same(meta, Metadata.GetMeta("SampleC"));
            // 被压住的 SampleCv2 产物内容不同: 提示一句, 带它的路径
            Assert.Contains(Path.Combine(dir, "SampleC.dll"), Assert.Single(result.Warnings));
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 登记_名字在TPA清单里的副本_不进名册_装载交给Default()
    {
        // 名字在 TPA 清单里的程序集(挑框架里的 System.Net.Ping, 本进程别处用不到): 运行时按名字解析一律落到 TPA 那份,
        // 别处的同名副本(这里字节都一样)不进名册、不算歧义; 显式装载这个副本也交给 Default, 拿到的是 TPA 那份。
        // TPA 那份在框架目录里、不在扫描范围内: 组里没有"归默认 ALC 的那份"可挑, 只能按名字认
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkAssemblies().Single(f =>
            string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase));
        var dir = Path.Combine(TempDir.Create(), "framework-copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, $"{name}.dll");
        File.Copy(tpa, copy, true);
        Assemblies.Clear();
        try
        {
            var result = Metadata.Scan([dir]);
            Assert.Empty(result.Metas);
            Assert.Null(Metadata.GetMeta(name));
            // 字节一样的副本不提示
            Assert.Empty(result.Warnings);

            var asm = Assemblies.Require(copy);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
            Assert.Equal(tpa, Path.GetFullPath(asm.Location), ignoreCase: true);
            Assert.Null(Assemblies.Get(name));
            // 临时装载也交给 Default: 内容一样, 拿回 TPA 那份
            Assert.Same(asm, Assemblies.Load(copy));
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 登记_名字在TPA清单里的副本内容不同_提示一句_装载报清楚()
    {
        // 名字在 TPA 清单里、内容和 TPA 那份不同的副本(现造两份: 版本 99 比 TPA 那份新, 版本 1 比它旧):
        // 照样不进名册、两份之间也不算歧义, 每份提示一句, 比 TPA 那份新的点明。
        // 显式装载: 旧的交给 Default 拿回 TPA 那份(兼容), 新的 Default 装不了, 报清楚; 临时装载新的同样报清楚
        const string name = "System.Net.Ping";
        var root = Path.Combine(TempDir.Create(), "framework-fake-" + Guid.NewGuid().ToString("N"));
        var v99 = Path.Combine(root, "a", $"{name}.dll");
        var v1 = Path.Combine(root, "b", $"{name}.dll");
        Fake(v99, name, new Version(99, 0, 0, 0));
        Fake(v1, name, new Version(1, 0, 0, 0));
        Assemblies.Clear();
        try
        {
            var result = Metadata.Scan([root]);
            Assert.Empty(result.Metas);
            Assert.Equal(2, result.Warnings.Count);
            Assert.Contains(result.Warnings, w => w.Contains(v99) && w.Contains("newer"));
            Assert.Contains(result.Warnings, w => w.Contains(v1) && !w.Contains("newer"));

            var old = Assemblies.Require(v1);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(old));
            Assert.Equal(Defaults.FrameworkFile(name), Path.GetFullPath(old.Location), ignoreCase: true);

            var e = Assert.ThrowsAny<Exception>(() => Assemblies.Require(v99));
            Assert.Contains("older than 99.0.0.0", e.Message);
            var load = Assert.ThrowsAny<Exception>(() => Assemblies.Load(v99));
            Assert.Contains("older than 99.0.0.0", load.Message);
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 临时装载_文件本身归Default的_拿回Default那份()
    {
        // 文件本身归 Default(装进默认 ALC 的 SampleC 拷贝; TPA 里的文件): 临时装载拿回 Default 里的那份, 不另起 ALC
        var c = Assemblies.Load(Samples.CInDefault);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(c));
        Assert.Same(c, Assemblies.Load(Samples.CInDefault));

        var tpa = Assemblies.Load(Defaults.FrameworkFile("System.Net.Ping")!);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(tpa));
    }

    [Fact]
    public void 临时装载_名字归Default的_版本相同内容不同也报错()
    {
        // 临时装载(热更第一步)装不了名字归 Default 的新内容: Default 只给它已有的那份,
        // 版本相同、内容不同(MVID 不同)也一样, 报"不能并排装", 不悄悄还回旧的那份
        const string name = "System.Net.Ping";
        var tpa = Defaults.FrameworkFile(name)!;
        var fake = Path.Combine(TempDir.Create(), "framework-same-" + Guid.NewGuid().ToString("N"), $"{name}.dll");
        Fake(fake, name, AssemblyName.GetAssemblyName(tpa).Version!);
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => Assemblies.Load(fake));
            Assert.Contains("side by side", e.Message);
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
            Assert.Single(Metadata.Scan([DirC]).Metas);
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 登记_同内容几份名字都对得上_按扫描目录先后()
    {
        // 同内容的两份都叫 SampleB.dll、都不归默认 ALC: 登记给定扫描目录里排在前面的那份,
        // 不看路径序(排在前面的目录故意起名 z-first, 按路径序它在后)
        var root = Path.Combine(TempDir.Create(), "order-" + Guid.NewGuid().ToString("N"));
        var first = Path.Combine(root, "z-first");
        var second = Path.Combine(root, "a-second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        File.Copy(Samples.B, Path.Combine(first, "SampleB.dll"), true);
        File.Copy(Samples.B, Path.Combine(second, "SampleB.dll"), true);
        Assemblies.Clear();
        try
        {
            var meta = Assert.Single(Metadata.Scan([first, second]).Metas);

            Assert.Equal(Path.Combine(first, "SampleB.dll"), meta.Dll, ignoreCase: true);
        }
        finally
        {
            Assemblies.Clear();
            Directory.Delete(root, true);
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
                Assert.Same(winners[0], Metadata.GetMeta("SampleC"));
            }
            finally
            {
                Assemblies.Clear();
            }
        }
    }

    [Fact]
    public void 登记_同名同MVID重复登记_不报错留先见()
    {
        // 同一个 dll 的两份拷贝先后登记(不同目录里的同一个 dll、同一文件换个路径写法再读, 都是这个形状):
        // 内容相同即同一份, 先见者留, 不许报撞名。Equals 有意只看身份(全名)+MVID、不看路径,
        // 扫描多个目录时依赖这条不变式, 钉住防止有人把路径塞回 Equals
        var dir = Path.Combine(TempDir.Create(), "same");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "SampleC.dll");
        File.Copy(Samples.C, copy, true);
        Assemblies.Clear();
        try
        {
            var first = Metadata.Read(Samples.C);
            Metadata.Read(copy);

            Assert.Same(first, Metadata.GetMeta("SampleC"));
        }
        finally
        {
            Assemblies.Clear();
        }
    }

    [Fact]
    public void 登记_与名册撞名_报错留原份()
    {
        // 名册已有 SampleC, 再来一份同名不同内容的(SampleCv2 的产物): 报撞名, 名册留原份。
        // "同名不同内容的几份整组不登记"在 Scan 的分组登记里, 那里按文件成组; 这里是单份登记, 撞名即拒
        Assemblies.Clear();
        try
        {
            var mine = Metadata.Read(Samples.C);

            var e = Assert.ThrowsAny<Exception>(() => Metadata.Read(Samples.Cv2));
            Assert.Contains("found ambiguous assembly", e.InnerException!.Message);

            Assert.Same(mine, Metadata.GetMeta("SampleC"));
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
        catch (Exception e) when (e.InnerException?.Message.Contains("found ambiguous assembly") == true)
        {
            return null;
        }
    }

    // 现造一个只有名字和版本的空程序集(内容和任何现成的都不同), 写到 file
    private static void Fake(string file, string name, Version version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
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
