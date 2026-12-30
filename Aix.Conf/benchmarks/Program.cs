using System.Diagnostics;

namespace Aix.Conf.Benchmarks;

/// <summary>
/// 用 tests/server.toml 估算加载文件、读取和更新配置的平均耗时与内存分配量。
/// 说明：先预热再计时，结果适合比较数量级。可在仓库根目录运行以下命令：
/// <code>dotnet run -c Release --project Aix.Conf/Aix.Conf.Benchmarks.csproj</code>
/// 历史测量结果及对应的机器环境见同目录 results.md。
/// </summary>
public static class Program
{
    // 输出运行环境和各项基准结果。读写基准共用已加载的配置，单独测量文件加载。
    public static void Main()
    {
        var tomlPath = Path.Combine(AppContext.BaseDirectory, "server.toml");
        var config = Config.Load(tomlPath);

        Console.WriteLine("== Aix.Conf 基准 ==");
        Console.WriteLine($"CPU      : {CpuName()}");
        Console.WriteLine($"逻辑核   : {Environment.ProcessorCount}");
        Console.WriteLine($"OS       : {Environment.OSVersion}");
        Console.WriteLine($"Runtime  : .NET {Environment.Version}");
        Console.WriteLine();

        Console.WriteLine($"{"操作",-12} {"ns/op",12} {"B/op",10}");
        Measure("Get 叶路径", 10_000_000, () => config.Get<string>("datasource.main.host"));
        Measure("Get 叶数值", 10_000_000, () => config.Get<int>("node.admin"));
        Measure("TryGet 未命中", 10_000_000, () => config.TryGet("no.such.path", out int _));
        Measure("Get 段绑定", 1_000_000, () => config.Get<RpcOptions>("rpc"));
        Measure("Set 叶路径", 1_000_000, () => config.Set("node.admin", 9091L));
        Measure("Set 段对象", 1_000_000, () => config.Set("datasource.main", new { Host = "10.0.0.1:3306" }));
        Measure("Load 文件", 10_000, () => Config.Load(tomlPath));
    }

    // 对整段循环计时，按执行次数计算单次平均耗时和当前线程的平均分配字节数。
    private static void Measure(string name, int iterations, Action action)
    {
        for (var i = 0; i < 1_000; i++) action();
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++) action();
        watch.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        var nsPerOp = watch.Elapsed.TotalNanoseconds / iterations;
        Console.WriteLine($"{name,-12} {nsPerOp,12:0.##} {bytes / (double)iterations,10:0.#}");
    }

    // 读取 Windows 注册表中的处理器型号，其他系统返回提示文字。
    private static string CpuName()
    {
        if (!OperatingSystem.IsWindows()) return "(非 Windows，读取 CPU 型号未实现)";
        return Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString", null) as string ?? "(未知)";
    }
}
