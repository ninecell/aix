using System.Buffers.Binary;
using System.Diagnostics;

// 计时包括批次生成、同步调用和取回结果。另用预先算好的结果及最终账本核验每批数据。
namespace ProcessLab;

internal static class Bench
{
    private const int Players = 100_000;
    private const int Warm = 2000;
    private const int Samples = 12000;

    internal static void Run(string mode)
    {
        using var service = new Endpoint(mode, 1, Players, 1);
        var expected = new Ledger(Players, 1);
        foreach (int batch in new[] { 1, 16, 128 }) Measure(mode, service, expected, batch);
    }

    private static void Fill(Span<byte> data, int index)
    {
        for (int offset = 0; offset < data.Length; offset += Ledger.CommandBytes)
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], index++);
    }

    private static void Measure(string mode, Endpoint service, Ledger expected, int batch)
    {
        var data = new byte[batch * Ledger.CommandBytes];
        var checks = new int[Warm + Samples];
        var results = new int[checks.Length];
        var times = new long[Samples];
        for (int i = 0; i < checks.Length; i++)
        {
            Fill(data, i * batch);
            checks[i] = expected.Apply(data);
        }
        var start = 0L;
        for (int i = 0; i < checks.Length; i++)
        {
            var t = Stopwatch.GetTimestamp();
            if (i == Warm) start = t;
            Fill(data, i * batch);
            int result = service.Update(data);
            if (i >= Warm) times[i - Warm] = Stopwatch.GetTimestamp() - t;
            results[i] = result;
        }
        var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        Lab.Require(results.AsSpan().SequenceEqual(checks), "Batch result mismatch");
        Lab.Require(expected.Bytes.SequenceEqual(service.Save(Players * 16)), "Final balance mismatch");
        Array.Sort(times);
        var us = 1e6 / Stopwatch.Frequency;
        Console.WriteLine($"bench mode={mode} batch={batch} samples={Samples} ops={batch * Samples / seconds:F0} " +
            $"p50_us={times[Samples / 2 - 1] * us:F3} p99_us={times[Samples * 99 / 100 - 1] * us:F3} " +
            $"worker_private={service.PrivateBytes()} driver_private={Lab.PrivateBytes()}");
    }
}
