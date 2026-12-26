using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;
using Xunit;

// 测试共用主配置空间、服务登记表和 AppContext 数据，并行执行会相互干扰。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Hosting.Tests;

// 提供测试用的示例程序集路径。
// 注意：测试工程不直接引用示例工程，否则默认加载上下文就能找到示例程序集，无法验证按节点方案加载的行为。
internal static class Samples
{
#if DEBUG
    private const string Config = "debug";
#else
    private const string Config = "release";
#endif

    // 当前构建配置对应的 SampleBoot 程序集路径。
    public static string Boot => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleBoot", Config, "SampleBoot.dll");

    // 检查示例程序集是否存在，缺失时提示先构建解决方案。
    public static void RequireAll()
    {
        Assert.True(File.Exists(Boot), $"sample dll not found: {Boot}, build the solution first");
    }
}

// 为直接启动节点的测试配置与命令行启动时相同的日志输出。
internal static class TestLog
{
    // 确保测试进程已配置日志，仅忽略重复配置的错误。
    // 说明：其他测试可能已释放日志工厂，因此不能缓存先前的配置状态。
    public static void Ensure()
    {
        // 重复配置时日志工厂会释放新传入的输出实例，不能复用旧实例。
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

// 为需要读写文件的测试提供临时目录。
internal static class TempDir
{
    // 创建按分钟命名的测试目录并返回路径。
    // 注意：同一分钟的测试会复用目录，复制同名文件时应允许覆盖。
    public static string Create()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-hosting-{DateTime.Now:yyyyMMdd-HHmm}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
