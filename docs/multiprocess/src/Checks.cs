using System.Runtime.InteropServices;

// 与被测算法分开写明预期值，另测对方改完状态、回信之前断线时不能自动重试。
namespace ProcessLab;

internal static class Checks
{
    internal static void Run(string mode)
    {
        var source = new long[] { 1200, 5, 1001, 0 };
        var bytes = MemoryMarshal.AsBytes(source.AsSpan()).ToArray();
        var command = new byte[Ledger.CommandBytes];
        foreach (var version in new[] { 1, 2, 3 })
        {
            using var worker = new Endpoint(mode, version, 2, 1);
            Lab.Require(worker.Restore(bytes, false) == Ledger.Hash(bytes), "Snapshot rejected");
            Lab.Require(worker.Update(command) == 1200 + version, "Unexpected formula");
            long[] expected = version == 3 ? [1203, 6, 3, 1001, 0, 0] : [1200 + version, 6, 1001, 0];
            Lab.Require(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(worker.Save(expected.Length * 8)),
                "Snapshot contents mismatch");
        }
        var model = new Ledger(2);
        try { model.Restore(bytes.AsSpan(1)); throw new Exception("Invalid snapshot accepted"); }
        catch (InvalidDataException) { }
        Lab.Require(Marshal.SizeOf<Header>() == Header.Size, "Incorrect header size");
        Fail(mode, Op.Exit, "disconnect");
        Fail(mode, Op.Stall, "timeout");
        Console.WriteLine($"check mode={mode} verified=true disconnect=unknown timeout=unknown");
    }

    private static void Fail(string mode, Op op, string reason)
    {
        using var worker = new Endpoint(mode, 1, 2, 1);
        var expected = $"service=1 version=1 pid={worker.Pid} request=1 reason={reason}";
        try { worker.Exchange(op, new byte[Ledger.CommandBytes]); }
        catch (IOException e) when (e.Message.Contains("outcome unknown") && e.Message.Contains(expected)) { return; }
        throw new InvalidDataException($"Unexpected response: {expected}");
    }
}
