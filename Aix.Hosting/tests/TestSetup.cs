using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;
using Xunit;

// 这些测试共享进程级的状态(Metadata 名册/主配置空间/AppContext 全局数据),
// 没法隔离, 关掉 xunit 的并行, 串行跑
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Hosting.Tests;

// 样例 dll 的位置。样例工程不被测试工程引用(一引用, 样例 dll 就拷进测试输出目录、进测试进程的依赖清单 TPA,
// 默认 ALC 按名字就能解析到它, 测不出"业务 dll 只在名册里"的情形), 产物在 artifacts 里, 按相对路径拿
internal static class Samples
{
#if DEBUG
    private const string Config = "debug";
#else
    private const string Config = "release";
#endif

    public static string Boot => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleBoot", Config, "SampleBoot.dll");

    // 样例没编译出来时给一句能看懂的报错, 不让测试死在找不到文件
    public static void RequireAll()
    {
        Assert.True(File.Exists(Boot), $"sample dll not found: {Boot}, build the solution first");
    }
}

// BooterTests 直构 Booter 起真进程链(正路是 Server.Prepare: 配好 LoggerFactory 再进 Booter),
// 测试里也统一经这里走同样的那一步: 带着 Serilog 输出实例 LoggerFactory.Config 切到正式管道。
// LoggerFactory.Config 进程只许一次: 已配置时再 Config 抛"called more than once", 只吞这一个(别的异常照抛)。
// 不缓存"配过了": LoggerSectionTests 结束时会把门面 Dispose 回默认控制台态,
// 缓存会让下一个碰 LoggerFactory 的类停在默认控制台态
internal static class TestLog
{
    public static void Ensure()
    {
        // 每次都新建实例: 被拒的那次由 LoggerFactory.Config 当场释放, 不留后台线程
        var options = LoggerSection.Default;
        try
        {
            LoggerFactory.Config(options, new SerilogProvider(options));
        }
        catch (InvalidOperationException e) when (e.Message.Contains("more than once"))
        {
        }
    }
}

// 测试写盘用的临时目录, 全套测试共用这个命名。
// 名字用"日期-时分"方便人翻看(不用 GUID); 同一分钟里的测试会撞进同一个目录,
// 反正都是写完当场读, 复用无害, 但拷贝文件时一律可覆盖, 防快速连跑两轮撞上旧文件
internal static class TempDir
{
    public static string Create()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-hosting-{DateTime.Now:yyyyMMdd-HHmm}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
