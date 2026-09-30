using System.Diagnostics;

namespace Loshu.Config.Benchmarks;

/// <summary>
/// Config 性能基准：数据就是 tests/ 里的真实节点配置文件 server.toml。
/// 一个 Stopwatch 括住整段循环再除以次数的老式测法，先预热再计时，看量级数字够用；
/// 每次操作的内存分配用 GC.GetAllocatedBytesForCurrentThread 前后差值除出来。
/// 跑法：dotnet run -c Release --project Loshu.Config/benchmarks
/// 结果随机器环境一起记录在同目录 results.md。
/// </summary>
public static class Program
{
    public static void Main()
    {
        string tomlPath = Path.Combine(AppContext.BaseDirectory, "server.toml");
        var config = Config.Load(tomlPath);

        Console.WriteLine("== Loshu.Config 基准 ==");
        Console.WriteLine($"CPU      : {CpuName()}");
        Console.WriteLine($"逻辑核   : {Environment.ProcessorCount}");
        Console.WriteLine($"OS       : {Environment.OSVersion}");
        Console.WriteLine($"Runtime  : .NET {Environment.Version}");
        Console.WriteLine();

        Console.WriteLine($"{"操作",-12} {"ns/op",12} {"B/op",10}");
        Measure("Get 叶路径", 10_000_000, () => config.Get("datasource.main.host"));
        Measure("TryGet 未命中", 10_000_000, () => config.TryGet("no.such.path", out _));
        Measure("Get 段路径", 10_000_000, () => config.Get("datasource"));
        Measure("Bind 类型绑定", 1_000_000, () => config.Bind<RpcOptions>());
        Measure("Set 叶路径", 1_000_000, () => config.Set("node.admin", 9091L));
        Measure("Set 段对象", 1_000_000, () => config.Set("datasource.main", new { Host = "10.0.0.1:3306" }));
        Measure("Load 文件", 10_000, () => Config.Load(tomlPath));
    }

    private static void Measure(string name, int iterations, Action action)
    {
        for (int i = 0; i < 1_000; i++)
        {
            action();
        }
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            action();
        }
        watch.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        double nsPerOp = watch.Elapsed.TotalNanoseconds / iterations;
        Console.WriteLine($"{name,-12} {nsPerOp,12:0.##} {bytes / (double)iterations,10:0.#}");
    }

    private static string CpuName()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "(非 Windows，读取 CPU 型号未实现)";
        }
        return Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString", null) as string ?? "(未知)";
    }
}
