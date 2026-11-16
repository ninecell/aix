using System.Reflection;
using Aix.Hosting.Assemblies;
using Xunit;

namespace Aix.Hosting.Tests;

// Registry.Load: 进程只装一次 -> 逐件装进各自的 ALC -> 连线依赖(AddRef, 缺了当场报)
// Default ALC 已占名字的件跳过不装(记 warn)。热更(Reload)拆掉待重做, 相关测试回归时再写
public class LoadTests
{
    public LoadTests()
    {
        Samples.RequireAll();
        // Registry 持有 logger 字段, 第一次碰它之前门面必须已配置
        TestLog.Ensure();
    }

    private static void Load(params string[] files)
    {
        Registry.Load(files);
    }

    // 名册是进程级静态的, 触碰名册的测试各自清场(Clear + try/finally), 不清会串到别的测试
    [Fact]
    public void 装载_每个dll一个ALC_依赖连线AddRef()
    {
        Registry.Clear();
        try
        {
            Load(Samples.A, Samples.B);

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
    public void 装载_装过一次再装_报错()
    {
        // Load 只在 boot 跑一次: 名册非空再 Load 就是二次装载, 当场报;
        // 换版/新增 dll 的正门是后续回归的热更(Reload)
        Registry.Clear();
        try
        {
            Load(Samples.C);

            var e = Assert.ThrowsAny<Exception>(() => Load(Samples.C));
            Assert.Contains("can only be called once", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_相对路径_报错()
    {
        Registry.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => Load("apps/SampleA.dll"));
            Assert.Contains("not absolute", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }

    [Fact]
    public void 装载_默认侧已占用的_跳过不装()
    {
        // xunit.core.dll 就在测试进程目录里, 名字归 Default ALC 一侧:
        // 跳过不装(同名装两份 = 同一类型两套身份)、不报错, 记 warn 留痕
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
        // 只装 SampleA 不装它引用的 SampleB: 名册里没有, 默认侧也不收, 连线时当场报;
        // 不报就要等运行期 JIT 才以 FileNotFound 炸出, 离装载现场太远
        Registry.Clear();
        try
        {
            var e = Assert.ThrowsAny<Exception>(() => Load(Samples.A));
            Assert.Contains("'SampleB'", e.Message);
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
