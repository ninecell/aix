using System.Reflection;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Registry.Require: 按需把 dll 装进各自的 ALC, 依赖在首次使用时经 Load 回调懒路由进名册;
// Default ALC 已占名字的件交给 Default 侧。热更(Reload)拆掉待重做, 相关测试回归时再写
// 候选来自 Setup 的扫描: 先扫后装是生产姿势(Aix.Run/Booter 都这么走), 测试同样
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

    // 名册与候选都是进程级静态的, 触碰的测试各自清场(Clear + try/finally), 不清会串到别的测试
    [Fact]
    public void 装载_每个dll一个ALC_依赖懒路由不重装()
    {
        Registry.Clear();
        try
        {
            Assemblies.Scan(DirA);
            var asmA = Registry.Require(Samples.A);

            // 真装载到位: A 调 B 触发懒路由(运行期解析走名册) 通
            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

            var alcA = AssemblyLoadContext.GetLoadContext(asmA)!;
            var asmB = Registry.GetAssembly("SampleB");
            var alcB = AssemblyLoadContext.GetLoadContext(asmB!)!;
            Assert.NotSame(alcA, alcB);
            Assert.True(alcA.IsCollectible);
            // ALC 名字就是程序集名(样例里恰与文件名相同), 排查问题时能在诊断里认出来
            Assert.Equal("SampleA", alcA.Name);
            // 各自 ALC 里只有自己: B 解析到名册那份, 不在 A 的 ALC 里装第二份
            Assert.Single(alcA.Assemblies);
            Assert.Single(alcB.Assemblies);
            // B 是 A 首次调用时装进名册的那份, 之后再有人要还是它
            Assert.Same(asmB, Registry.Require(Samples.B));

            // 总表(Discover 扫的): 两件都在
            Assert.Contains(asmA, Registry.Assemblies());
            Assert.Contains(asmB!, Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_下行依赖首次调用时才进来()
    {
        Registry.Clear();
        try
        {
            // 只 Require SampleA 一个: 它引用的 SampleB 不随之装载;
            // 首次真正调用到 B 的代码, 运行期解析才经 Load 回调把它带进名册
            Assemblies.Scan(DirA);
            var asmA = Registry.Require(Samples.A);

            Assert.Null(Registry.GetAssembly("SampleB"));
            Assert.NotNull(Registry.GetAssembly("SampleA"));

            Assert.Equal("alpha-beta", InvokeUseBeta(asmA));
            Assert.NotNull(Registry.GetAssembly("SampleB"));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_重复装载_返回名册里同一份()
    {
        Registry.Clear();
        try
        {
            // Require 幂等: 重复调用返回现役那份, 不装第二份(同名装两份 = 同一类型两套身份);
            // 换版/新增 dll 的正门是后续回归的热更(Reload)
            Assemblies.Scan(DirC);

            var first = Registry.Require(Samples.C);
            var second = Registry.Require(Samples.C);

            Assert.Same(first, second);
            Assert.Single(Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_默认侧已占用的_走Default不进名册()
    {
        // xunit.core.dll 就在测试进程目录里, 名字归 Default ALC 一侧:
        // 交给 Default 装载(返回它已有的那份), 名册不收(收了就是同一类型两套身份)
        Registry.Clear();
        try
        {
            var xunit = Path.Combine(AppContext.BaseDirectory, "xunit.core.dll");
            // 先把 Default 已装的那份拿在手里: "走Default"钉的就是返回它, 不是另装的新份
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "xunit.core");
            var asm = Registry.Require(xunit);

            Assert.Same(loaded, asm);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(asm));
            Assert.Null(Registry.GetAssembly("xunit.core"));
            Assert.Empty(Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_文件不存在_报读元数据失败()
    {
        Registry.Clear();
        try
        {
            // 用系统临时目录拼不存在的全路径, 不写死盘符, 换平台跑也不跑偏到"不是全路径"
            var missing = Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll");
            var e = Assert.ThrowsAny<Exception>(() => Registry.Require(missing));
            Assert.Contains("failed to read assembly metadata", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_缺依赖_装载通过首次使用时报FileNotFound()
    {
        Registry.Clear();
        try
        {
            // 只把 SampleA 拷进一个空目录再扫: 候选里没有 SampleB, 名册/Default 侧也没有,
            // Require 本身能过(装载零解析), 首次调用到 B 的代码才以 FileNotFound 炸出——
            // 这是懒装用装载时对账换来的代价, 诊断离装载现场远了
            var dir = Path.Combine(TempDir.Create(), "only-a");
            Directory.CreateDirectory(dir);
            File.Copy(Samples.A, Path.Combine(dir, "SampleA.dll"), true);
            Assemblies.Scan(dir);
            // 前提钉住: 扫描确实登记了 SampleA(区分"候选缺失"与"解析落空"两条失败路)
            Assert.NotNull(Registry.GetMeta("SampleA"));

            var asmA = Registry.Require(Path.Combine(dir, "SampleA.dll"));
            var e = Assert.Throws<TargetInvocationException>(() => InvokeUseBeta(asmA));
            Assert.IsType<FileNotFoundException>(e.InnerException);
            Assert.Contains("SampleB", e.InnerException!.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_互不相干的_各自就位()
    {
        Registry.Clear();
        try
        {
            Assemblies.Scan(DirB, DirC);
            Registry.Require(Samples.B);
            Registry.Require(Samples.C);

            // 名册是按名字查的表, 不承诺登记顺序(懒装下顺序也不承载正确性)
            var names = Registry.Assemblies().Select(a => a.GetName().Name).ToHashSet();
            Assert.Equal(2, names.Count);
            Assert.Contains("SampleB", names);
            Assert.Contains("SampleC", names);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_同名两份拷贝_候选只认一份()
    {
        // 同一程序集复制成两个文件名进同一部署树: 身份键是程序集名, 只认一份,
        // 不报错也不装两份(文件改名装载照常是合法摆法; 同名不同版本要不要报还是悬案)。
        // 认的是"先见者", 但目录枚举顺序没有契约谁先见不可控, 这里只钉得住"只认一份"
        var dir = Path.Combine(TempDir.Create(), "dup");
        Directory.CreateDirectory(dir);
        File.Copy(Samples.B, Path.Combine(dir, "SampleB.dll"), true);
        File.Copy(Samples.B, Path.Combine(dir, "Renamed.dll"), true);
        Registry.Clear();
        try
        {
            Assemblies.Scan(dir);
            Assert.Single(Registry.Files());

            Registry.Require(Registry.Files().Single());
            Assert.Single(Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public async Task 登记_同名不同MVID并发_恰好一方不报错()
    {
        // 两份同名不同 MVID 的 meta 并发抢登记: 恰好一方不报错(入册的就是它),
        // 另一方拿到赢家那份报撞名。
        // 先查再插的两步走会被交错绕过(千轮实测 10~24 轮两边都"无声成功"),
        // 这里每轮钉的都是不变式: 成功至多一份, 名册里就是成功那份——两步走的版本会间歇性红
        for (var round = 0; round < 300; round++)
        {
            Registry.Clear();
            try
            {
                var a = FakeMeta("RaceDll", Guid.NewGuid());
                var b = FakeMeta("RaceDll", Guid.NewGuid());

                var winners = (await Task.WhenAll(
                    Task.Run(() => TryAdd(a)),
                    Task.Run(() => TryAdd(b)))).Where(w => w is not null).ToList();

                Assert.Single(winners);
                Assert.Same(winners[0], Registry.GetMeta("RaceDll"));
            }
            finally
            {
                Registry.Clear();
            }
        }
    }

    [Fact]
    public void 登记_同名同MVID重复登记_不报错留先见()
    {
        // 同名同 MVID 的两个不同实例(二次 Scan 同一目录/路径写法不合重读, 都是这个形状):
        // 内容等价即同一份, 先见者留, 不许报 ambiguous。Equals 有意不看 File/Version/Refs,
        // 这条不变式被 Scan 的二次调用和 GetMetaByFile 依赖着, 钉住防止有人把 File 塞回 Equals
        Registry.Clear();
        try
        {
            var mvid = Guid.NewGuid();
            var first = FakeMeta("SameDll", mvid);
            var second = FakeMeta("SameDll", mvid);

            Registry.AddMeta(first, second);

            Assert.Same(first, Registry.GetMeta("SameDll"));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 登记_批内有撞名_整批不入册()
    {
        // 同批两份同名不同 MVID: 一条都不进(全有或全无), 不是"冲突项之前的先留下"
        Registry.Clear();
        try
        {
            var ok = FakeMeta("OkDll", Guid.NewGuid());
            var bad1 = FakeMeta("ClashDll", Guid.NewGuid());
            var bad2 = FakeMeta("ClashDll", Guid.NewGuid());

            var e = Assert.ThrowsAny<Exception>(() => Registry.AddMeta(ok, bad1, bad2));
            Assert.Contains("found ambiguous assembly: ClashDll", e.Message);

            Assert.Null(Registry.GetMeta("OkDll"));
            Assert.Null(Registry.GetMeta("ClashDll"));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 登记_与名册撞名_整批不入册()
    {
        // 扫描降级路径的形状: 名册已有 exe 侧的份, basedir 批里来了不同内容的同名 +
        // 无辜的其他 dll——批整体被拒, 不留"冲突项之前的已入册"的半可用状态
        Registry.Clear();
        try
        {
            var mine = FakeMeta("Shared", Guid.NewGuid());
            Registry.AddMeta(mine);

            var other = FakeMeta("OtherDll", Guid.NewGuid());
            var clash = FakeMeta("Shared", Guid.NewGuid());

            Assert.ThrowsAny<Exception>(() => Registry.AddMeta(other, clash));

            Assert.Null(Registry.GetMeta("OtherDll"));
            Assert.Same(mine, Registry.GetMeta("Shared"));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_装进来的字节与名册对不上_报错()
    {
        // 扫描之后文件被换(名册记旧 MVID, 磁盘是新字节) = 新旧两版混进同一进程的口子。
        // 不真动共享的样例产物: 拿真 meta 涂改 MVID 复现同一错位, 装载后对账必须拦下
        Registry.Clear();
        try
        {
            Assemblies.Scan(DirB);
            var tampered = Registry.GetMeta("SampleB")! with { Guid = Guid.NewGuid() };

            var e = Assert.ThrowsAny<Exception>(() => Registry.Require(tampered));
            Assert.Contains("changed since scan", e.Message);
            // 拦下后不进现役名册
            Assert.Null(Registry.GetAssembly("SampleB"));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_默认侧返回的与名册对不上_报错()
    {
        // Default 侧同样对账: 名字归 Default(已装那份)时返回的是它已装的实例,
        // 与名册记的 MVID 对不上(扫描后文件被换/同名两处不同内容)一样要拦
        Registry.Clear();
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "xunit.core.dll");
            var tampered = Meta.Read(file) with { Mvid = Guid.NewGuid() };

            var e = Assert.ThrowsAny<Exception>(() => Registry.Require(tampered));
            Assert.Contains("changed since scan", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    // 造一份不落盘的 meta: 登记只看名字+MVID, 文件路径只出现在报错文案里不会被碰
    private static Meta FakeMeta(string name, Guid mvid)
    {
        return new(name, new Version(1, 0), mvid, Path.Combine(Path.GetTempPath(), $"{name}.dll"), []);
    }

    // 抢登记: 成功返回那份 meta, 撞名抛错返回 null(抛的内容不重要, 谁抛了才重要)
    private static Meta? TryAdd(Meta meta)
    {
        try
        {
            Registry.AddMeta(meta);
            return meta;
        }
        catch (Exception)
        {
            return null;
        }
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
