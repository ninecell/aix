using System.Runtime.Loader;
using Xunit;

// 上下文登记表和 AppContext 数据由进程共享，测试串行运行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Alc.Tests;

// 提供各个测试样例的文件路径。
// 说明：测试工程不直接引用样例，以免默认环境提前找到本应由测试单独加载的程序集。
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

    // SampleC 新版的路径。两版程序集同名，模块版本标识不同。
    public static string Cv2 => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleCv2", Config, "SampleC.dll");

    // 供测试区分默认环境与独立环境所用的两份 SampleC 文件。
    // 说明：首次访问时复制 SampleC 并将副本加载到默认环境，之后始终返回同一副本的路径。
    public static string CInDefault => LoadedC.Value;

    // 将 SampleC 的副本加载到默认环境，使用正斜杠以验证 Windows 路径比较。
    private static readonly Lazy<string> LoadedC = new(() =>
    {
        var dir = Path.Combine(TempDir.Create(), "default-c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "SampleC.dll");
        File.Copy(C, copy, true);
        AssemblyLoadContext.Default.LoadFromAssemblyPath(copy.Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return copy;
    });

    // 检查所有样例是否已构建，缺失时报告文件路径。
    public static void RequireAll()
    {
        foreach (var file in new[] { A, B, C, Cv2 })
            Assert.True(File.Exists(file), $"sample dll not found: {file}, build the solution first");
    }
}

// 为装载测试提供临时目录。
internal static class TempDir
{
    // 创建并返回按分钟命名的目录。
    // 注意：同一分钟内目录会共用。需要替换或删除文件时，请另建独立子目录。
    public static string Create()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-alc-{DateTime.Now:yyyyMMdd-HHmm}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
