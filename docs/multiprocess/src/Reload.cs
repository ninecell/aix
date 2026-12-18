using System.Buffers.Binary;
using static ProcessLab.Lab;
using static System.Diagnostics.Stopwatch;

// 单一调用方在整笔业务结束后换路由。所有候选都通过检查之前，旧进程保留原状态。
namespace ProcessLab;

internal sealed class Reload(string mode, int count, string scenario)
{
    private readonly int _changed = scenario == "single" ? 1 : 2;
    private readonly List<Endpoint> _all = [];
    private long _exportTicks, _hashTicks, _importTicks;

    internal static void Run(string mode, int count, string scenario)
    {
        Require(count is > 0 and <= 2_000_000, "Invalid player count");
        Require(scenario is "single" or "shared" or "reject" or "delay", "Invalid scenario");
        var trial = new Reload(mode, count, scenario);
        var errors = new List<Exception>();
        try { trial.Execute(); }
        catch (Exception e) { errors.Add(e); }
        // 一次退出失败不能阻止其余子进程清理，也不能丢掉最早的错误。
        foreach (var child in trial._all)
        {
            try { child.Dispose(); }
            catch (Exception e) { errors.Add(e); }
        }
        if (errors.Count > 0) throw new AggregateException(errors);
    }

    private Endpoint Start(int version, int service)
    {
        var worker = new Endpoint(mode, version, count, service);
        _all.Add(worker);
        return worker;
    }

    private void Execute()
    {
        var original = new[] { Start(1, 1), Start(1, 2) };
        using var monitor = new Heartbeat(Start(1, 3));
        using var traffic = new Traffic(original, monitor);
        traffic.Open();
        var before = _all.Sum(e => e.PrivateBytes());
        var driver = PrivateBytes();
        var candidate = original.ToArray();
        var begin = GetTimestamp();
        for (int i = 0; i < _changed; i++) candidate[i] = Start(_changed == 1 ? 2 : 3, original[i].Service);
        var ready = GetTimestamp();
        traffic.Pause(scenario == "delay");
        var drained = GetTimestamp();
        int completed = traffic.Count;
        bool commit = Prepare(original, candidate);
        var prepared = GetTimestamp();
        Require(commit == (scenario != "reject"), "Wrong reload decision");
        traffic.Resume(commit ? candidate : original);
        var overlap = _all.Sum(e => e.PrivateBytes());
        var driverOverlap = PrivateBytes();
        var close = GetTimestamp();
        foreach (var e in (commit ? original : candidate).Take(_changed)) e.Dispose();
        var closed = GetTimestamp();
        var after = monitor.Worker.PrivateBytes() + traffic.Routes.Sum(e => e.PrivateBytes());
        Verify(traffic, completed, commit);
        Require(traffic.Beats > 0, "Unrelated worker made no progress during pause");
        Console.WriteLine($"reload mode={mode} case={scenario} records={count} changed={_changed} committed={commit} " +
            $"start_ms={Ms(begin, ready):F3} drain_ms={Ms(traffic.PausedAt, drained):F3} export_ms={Ms(0, _exportTicks):F3} " +
            $"hash_ms={Ms(0, _hashTicks):F3} import_ms={Ms(0, _importTicks):F3} prepare_ms={Ms(drained, prepared):F3} " +
            $"pause_ms={Ms(traffic.PausedAt, traffic.FirstAfter):F3} exit_ms={Ms(close, closed):F3} " +
            $"old_ops={completed} resumed_ops={traffic.Count - completed} other_ops={traffic.Beats} " +
            $"workers_before={before} workers_overlap={overlap} workers_after={after} driver_before={driver} driver_overlap={driverOverlap}");
    }

    private bool Prepare(Endpoint[] previous, Endpoint[] next)
    {
        for (int i = 0; i < _changed; i++)
        {
            var t = GetTimestamp();
            var snapshot = previous[i].Save(count * 16);
            var saved = GetTimestamp();
            var expected = Ledger.Hash(snapshot);
            var hashed = GetTimestamp();
            var actual = next[i].Restore(snapshot, scenario == "reject" && i == _changed - 1);
            _importTicks += GetTimestamp() - hashed;
            _exportTicks += saved - t;
            _hashTicks += hashed - saved;
            if (actual == expected) continue;
            Require(i == 1 && scenario == "reject" && actual == ~expected, "Unexpected restore error");
            return false;
        }
        return true;
    }

    // 按请求序号重放，校验所有余额和次数，数据升级时还要逐个验证新增列。
    private void Verify(Traffic traffic, int completed, bool commit)
    {
        Require(completed >= 256 && traffic.Count == completed + 256, "Missing traffic across switch");
        for (int i = 0; i < traffic.Routes.Length; i++)
        {
            var worker = traffic.Routes[i];
            int version = !commit || i >= _changed ? 1 : _changed == 1 ? 2 : 3;
            Require(worker.Service == i + 1 && worker.Version == version, "Unexpected live route");
            var model = new Ledger(count, 1);
            Replay(model, i, 1, completed);
            if (version != 1)
            {
                var restored = new Ledger(count, version);
                restored.Restore(model.Bytes);
                model = restored;
            }
            Replay(model, i, completed + 1, traffic.Count);
            Require(model.Bytes.SequenceEqual(worker.Save(model.Bytes.Length)), "Incorrect state after reload");
        }
    }

    private static void Replay(Ledger model, int service, int from, int to)
    {
        Span<byte> bytes = stackalloc byte[Ledger.CommandBytes];
        for (int n = from; n <= to; n++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes, n + service * 7);
            model.Apply(bytes);
        }
    }
}
