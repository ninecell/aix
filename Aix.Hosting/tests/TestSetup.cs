using Xunit;

// 这些测试共享进程级的状态(LibAssemblies/AppAssemblies 的登记表/Configure 缓存/AppContext 全局数据),
// 没法隔离, 关掉 xunit 的并行, 串行跑
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Hosting.Tests;

// 样例 dll 的位置。样例工程不被测试工程引用(一引用就进测试进程的依赖清单,
// 样例名会被"默认 ALC 一侧"的检查当成已占名字拒掉), 产物在 artifacts 里, 按相对路径拿
internal static class Samples
{
#if DEBUG
    private const string Config = "debug";
#else
    private const string Config = "release";
#endif

    public static string A => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleA", Config, "SampleA.dll");
    public static string B => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleB", Config, "SampleB.dll");
    public static string C => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleC", Config, "SampleC.dll");
    public static string Boot => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleBoot", Config, "SampleBoot.dll");

    // 样例没编译出来时给一句能看懂的报错, 不让测试死在找不到文件
    public static void RequireAll()
    {
        foreach (var file in new[] { A, B, C, Boot })
            Assert.True(File.Exists(file), $"sample dll not found: {file}, build the solution first");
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
