using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Horology;

namespace SerBench.Bench;

// 进程内运行（InProcessEmitToolchain）：BenchmarkDotNet 默认会给每个基准另生成一个工程重新编译再跑，
// 这里省掉那一步，直接在本进程里跑生成的基准代码。
// 代价：所有基准共用一个进程（已用 -c Release 编译、启动后 JIT 状态一致、工作站 GC），相对比较可信，绝对值比独立进程略偏乐观。
public static class BenchConfig
{
    public static readonly IConfig Instance = ManualConfig.Create(DefaultConfig.Instance)
        .AddJob(Job.Default
            .WithToolchain(InProcessEmitToolchain.Instance)
            .WithLaunchCount(1)
            .WithWarmupCount(3)
            .WithIterationCount(15)
            .WithIterationTime(TimeInterval.FromMilliseconds(150)))
        .AddDiagnoser(MemoryDiagnoser.Default)
        // 导出器沿用 DefaultConfig 自带的（github markdown / html / csv），再 Add 一次会报 "already present"
        .WithArtifactsPath(Path.Combine("results", "bench"));
}
