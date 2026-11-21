using System.Reflection;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Registry.Load/Require: 按需把 dll 装进各自的 ALC -> 连线依赖(AddRef, 缺了当场报)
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

    private static void Load(params string[] files)
    {
        Registry.Load(files);
    }

    // 名册与候选都是进程级静态的, 触碰的测试各自清场(Clear + try/finally), 不清会串到别的测试
    [Fact]
    public void 装载_每个dll一个ALC_依赖连线AddRef()
    {
        Registry.Clear();
        try
        {
            Registry.Setup(DirA);
            Load(Samples.A);

            Registry.TryGet("SampleA", out var a);
            Registry.TryGet("SampleB", out var b);
            var alcA = a!.Alc;
            var alcB = b!.Alc;
            Assert.NotSame(alcA, alcB);
            Assert.True(alcA.IsCollectible);
            // ALC 名字就是程序集名(样例里恰与文件名相同), 排查问题时能在诊断里认出来
            Assert.Equal("SampleA", alcA.Name);
            // 各自 ALC 里只有自己; A 解析 B 用的是连线时注册进去的那份实例
            Assert.Single(alcA.Assemblies);
            Assert.Single(alcB.Assemblies);
            // 真装载到位: A 调 B(运行期解析走连线) 通
            Assert.Equal("alpha-beta", InvokeUseBeta(a.Assembly));

            // 总表(Discover 扫的): 两件都在, 就是名册里那两份
            Assert.Contains(a.Assembly, Registry.Assemblies());
            Assert.Contains(b.Assembly, Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_下行依赖随根一并带进来()
    {
        Registry.Clear();
        try
        {
            // 只点 SampleA 一个名字, 它引用的 SampleB 沿引用表一起进名册
            Registry.Setup(DirA);
            Load(Samples.A);

            Assert.True(Registry.TryGet("SampleB", out _));
            Assert.True(Registry.TryGet("SampleA", out _));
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
            Registry.Setup(DirC);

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
            Load(xunit);

            Assert.False(Registry.TryGet("xunit.core", out _));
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
            var e = Assert.ThrowsAny<Exception>(() => Load(missing));
            Assert.Contains("failed to read assembly metadata", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_缺依赖_连线时报错()
    {
        Registry.Clear();
        try
        {
            // 只把 SampleA 拷进一个空目录再扫: 候选里没有 SampleB, 名册/Default 侧也没有,
            // 连线时当场报; 不报就要等运行期 JIT 才以 FileNotFound 炸出, 离装载现场太远
            var dir = Path.Combine(TempDir.Create(), "only-a");
            Directory.CreateDirectory(dir);
            File.Copy(Samples.A, Path.Combine(dir, "SampleA.dll"), true);
            Registry.Setup(dir);

            var e = Assert.ThrowsAny<Exception>(() => Load(Path.Combine(dir, "SampleA.dll")));
            Assert.Contains("'SampleB'", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_被依赖的在前_名册登记序即装载序()
    {
        Registry.Clear();
        try
        {
            Registry.Setup(DirA);
            Load(Samples.A);

            // 名册按装载序登记, 装载序 = 拓扑序(被依赖的在前): SampleB 先于 SampleA 就位,
            // SampleA 的名册快照里才有它
            Assert.Equal(["SampleB", "SampleA"],
                Registry.Assemblies().Select(a => a.GetName().Name));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_互不相干的_按调用序各自就位()
    {
        Registry.Clear();
        try
        {
            Registry.Setup(DirB, DirC);
            Load(Samples.B, Samples.C);

            Assert.Equal(["SampleB", "SampleC"],
                Registry.Assemblies().Select(a => a.GetName().Name));
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_同名两份拷贝_候选只认先见者()
    {
        // 同一程序集复制成两个文件名进同一部署树: 身份键是程序集名, 只认先见的那份,
        // 不报错也不装两份(文件改名装载照常是合法摆法; 同名不同版本要不要报还是悬案)
        var dir = Path.Combine(TempDir.Create(), "dup");
        Directory.CreateDirectory(dir);
        File.Copy(Samples.B, Path.Combine(dir, "SampleB.dll"), true);
        File.Copy(Samples.B, Path.Combine(dir, "Renamed.dll"), true);
        Registry.Clear();
        try
        {
            Registry.Setup(dir);
            Assert.Single(Registry.Files);

            Load(Registry.Files.Single());
            Assert.Single(Registry.Assemblies());
        }
        finally
        {
            Registry.Clear();
        }
    }

    // 反射调 SampleA.Alpha.UseBeta: 它用到 SampleB 的类型,
    // 只有走到这一步运行时才会解析 SampleB, 也就是唯一能触发"连线路由"的时机。
    // 类型/方法是样例里写死的, 反射找不到等于测试自身写错了, null 抹平即可
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }
}
