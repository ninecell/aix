using System.Runtime.Loader;
using Xunit;

// 这些测试共享进程级的状态(Metadata 名册/Assemblies 现役表/AppContext 全局数据),
// 没法隔离, 关掉 xunit 的并行, 串行跑
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Alc.Tests;

// 样例 dll 的位置。样例工程不被测试工程引用(一引用, 样例 dll 就拷进测试输出目录、进测试进程的依赖清单 TPA,
// 默认 ALC 按名字就能解析到它, 测不出"业务 dll 只在名册里"的情形), 产物在 artifacts 里, 按相对路径拿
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

    // SampleC 的另一版: 程序集名同为 SampleC, 内容不同(MVID 不同)
    public static string Cv2 => Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleCv2", Config, "SampleC.dll");

    // 装进默认 ALC 的一份 SampleC 拷贝(在独立临时目录里, 不在 TPA 清单里), 返回它的路径。
    // 整个测试进程只装一次: 默认 ALC 卸不掉, 同名再装只会拿回第一份, 要"归默认 ALC 的文件"的测试都用这一份。
    // 装入时故意用正斜杠写法(Windows 上与 GetFullPath 的写法不同): Location 原样记着, 钉"宿主给的路径要统一写法再比较"。
    // 只占这个临时路径(按路径判断), 别的测试用的样例路径不受影响; 挑 SampleC 不挑 SampleB: 有测试依赖默认 ALC 按名字解析不到 SampleB
    public static string CInDefault => LoadedC.Value;

    private static readonly Lazy<string> LoadedC = new(() =>
    {
        var dir = Path.Combine(TempDir.Create(), "default-c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "SampleC.dll");
        File.Copy(C, copy, true);
        AssemblyLoadContext.Default.LoadFromAssemblyPath(copy.Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return copy;
    });

    // 样例没编译出来时给一句能看懂的报错, 不让测试死在找不到文件
    public static void RequireAll()
    {
        foreach (var file in new[] { A, B, C, Cv2 })
            Assert.True(File.Exists(file), $"sample dll not found: {file}, build the solution first");
    }
}

// 测试写盘用的临时目录, 全套测试共用这个命名。
// 名字用"日期-时分"方便人翻看(不用 GUID); 同一分钟里的测试会撞进同一个目录,
// 写完当场读的复用无害, 但拷贝文件时一律可覆盖, 防快速连跑两轮撞上旧文件;
// 扫描后还要改/删文件的测试在下面另起带 GUID 的子目录, 防同时跑的两个测试进程改到对方的文件
internal static class TempDir
{
    public static string Create()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-alc-{DateTime.Now:yyyyMMdd-HHmm}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
