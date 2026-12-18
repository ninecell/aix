using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

// 发送端按固定帧表突发发包，不等待回包；主线程逐包执行同一业务动作。
// 预热后仅统计完整帧从首次发包到收齐的耗时，缺包帧单列，调度落后另计。
namespace ProcessLab;

internal static class Battle
{
    const int Warmup = 30, Frames = 120, Hz = 60, Size = 64;
    static long Now() => Stopwatch.GetTimestamp();
    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    internal static void Run(string mode)
    {
        foreach (int burst in new[] { 128, 512 })
        {
            using var worker = new Endpoint(mode, 1, 100_000, 1);
            new Scenario(burst).Measure(mode, worker);
        }
    }

    static Socket Bind()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            ReceiveBufferSize = 4 << 20, SendBufferSize = 4 << 20,
            ReceiveTimeout = 50, SendTimeout = 500
        };
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }

    static bool Receive(Socket socket, byte[] data)
    {
        try { return socket.Receive(data) == Size; }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { return false; }
    }

    sealed class Scenario(int burst)
    {
        readonly long[] _started = new long[Frames], _last = new long[Frames];
        readonly double[] _lag = new double[Frames];
        readonly int[] _counts = new int[Frames];
        readonly int?[] _expected = new int?[(Warmup + Frames) * burst];
        readonly int?[] _actual = new int?[(Warmup + Frames) * burst];
        readonly int[] _order = new int[(Warmup + Frames) * burst];
        int _sent, _received, _duplicates, _applied, _repeated, _processed;
        long _start, _deadline;
        volatile bool _stop;
        Exception? _failure;

        long Due(int frame) => _start + frame * Stopwatch.Frequency / Hz;
        bool Active() => !_stop && Now() < _deadline && Volatile.Read(ref _failure) is null;

        void StartClock()
        {
            _start = Now() + Stopwatch.Frequency / 100;
            Volatile.Write(ref _deadline, Due(Warmup + Frames) + 2 * Stopwatch.Frequency);
        }

        internal void Measure(string mode, Endpoint worker)
        {
            using var entry = Bind();
            using var sender = Bind();
            using var replies = Bind();
            sender.Connect(entry.LocalEndPoint ?? throw new InvalidOperationException("Missing entry address."));
            var destination = replies.LocalEndPoint ?? throw new InvalidOperationException("Missing reply address.");
            using var ready = new Barrier(3, _ => StartClock());
            var rx = Launch(8, ready, () => Collect(replies));
            var tx = Launch(6, ready, () => Send(sender));
            try
            {
                if (!ready.SignalAndWait(3000)) throw new TimeoutException("UDP startup timed out.", _failure);
                Serve(entry, destination, worker);
            }
            finally
            {
                _stop = true;
                if (!tx.Join(1000) | !rx.Join(1000))
                {
                    sender.Dispose();
                    replies.Dispose();
                    if (!tx.Join(1000) | !rx.Join(1000)) throw new TimeoutException("UDP thread did not stop.");
                }
            }
            Verify(worker);
            Report(mode);
        }

        Thread Launch(int core, Barrier ready, ThreadStart action)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    Lab.Pin(core);
                    if (!ready.SignalAndWait(3000)) throw new TimeoutException("UDP thread startup timed out.");
                    action();
                }
                catch (Exception e) { Interlocked.CompareExchange(ref _failure, e, null); }
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }

        void Serve(Socket entry, EndPoint destination, Endpoint worker)
        {
            var data = new byte[Size];
            while (Active())
            {
                if (!Receive(entry, data))
                {
                    if (Volatile.Read(ref _received) == Frames * burst) break;
                    continue;
                }
                int index = BinaryPrimitives.ReadInt32LittleEndian(data) - 1;
                if (!Active()) break;
                if ((uint)index >= (uint)_expected.Length) throw new InvalidDataException("Invalid input sequence.");
                if (_expected[index] != null)
                {
                    if (index >= Warmup * burst) _repeated++;
                    continue;
                }
                int result = worker.Update(data);
                _order[_applied++] = index;
                if (index >= Warmup * burst) _processed++;
                _expected[index] = result;
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), result);
                entry.SendTo(data, destination);
            }
        }

        void Send(Socket sender)
        {
            var data = new byte[Size];
            for (int frame = 0; frame < Warmup + Frames && Active(); frame++)
            {
                long due = Due(frame);
                while (Now() < due && Active()) Thread.SpinWait(32);
                if (frame >= Warmup)
                {
                    int i = frame - Warmup;
                    _started[i] = Now();
                    _lag[i] = Ms(_started[i] - due);
                }
                for (int j = 1; j <= burst && Active(); j++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(data, frame * burst + j);
                    sender.Send(data);
                    if (frame >= Warmup) _sent++;
                }
            }
        }

        void Collect(Socket replies)
        {
            var data = new byte[Size];
            while (Active())
            {
                if (!Receive(replies, data)) continue;
                long now = Now();
                if (now >= _deadline) break;
                int index = BinaryPrimitives.ReadInt32LittleEndian(data) - 1;
                if ((uint)index >= (uint)_actual.Length) throw new InvalidDataException("Invalid reply sequence.");
                int result = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
                int frame = index / burst - Warmup;
                if (_actual[index] is int previous)
                {
                    if (previous != result) throw new InvalidDataException($"Conflicting reply for sequence {index + 1}.");
                    if (frame >= 0) _duplicates++;
                    continue;
                }
                _actual[index] = result;
                if (frame < 0) continue;
                _counts[frame]++;
                _last[frame] = now;
                Volatile.Write(ref _received, _received + 1);
            }
        }

        void Verify(Endpoint worker)
        {
            if (_failure != null) throw new InvalidOperationException("UDP thread failed.", _failure);
            // 按入口实际收包顺序重放，不能假定 UDP 保序或没有丢包。
            var model = new Ledger(100_000);
            var bytes = new byte[Size];
            foreach (int index in _order.AsSpan(0, _applied))
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes, index + 1);
                if (model.Apply(bytes) != _expected[index]) throw new InvalidDataException("UDP update mismatch.");
            }
            Lab.Require(model.Bytes.SequenceEqual(worker.Save(model.Bytes.Length)), "UDP ledger mismatch");
            for (int i = 0; i < _actual.Length; i++)
                if (_actual[i] is int result && result != _expected[i])
                    throw new InvalidDataException($"Reply mismatch for sequence {i + 1}: expected {_expected[i]}, got {result}.");
            if (_sent != Frames * burst) throw new TimeoutException("UDP sender missed the deadline.");
        }

        void Report(string mode)
        {
            var latency = Enumerable.Range(0, Frames).Where(i => _counts[i] == burst)
                .Select(i => Ms(_last[i] - _started[i])).Order().ToArray();
            Lab.Require(latency.Length != 0, "No complete UDP frames");
            int missed = Enumerable.Range(0, Frames).Count(i => _counts[i] < burst || _last[i] > Due(i + Warmup + 1));
            Array.Sort(_lag);
            int late = latency.Count(ms => ms > 1000.0 / Hz);
            Console.WriteLine($"battle mode={mode} hz={Hz} packets_per_frame={burst} packet_bytes={Size} frames={Frames} " +
                $"sent={_sent} processed={_processed} received={_received} missing={_sent - _received} " +
                $"duplicate_inputs={_repeated} duplicates={_duplicates} deadline_misses={missed} complete={latency.Length} " +
                $"incomplete_frames={Frames - latency.Length} over_budget_frames={late} budget_ms={1000.0 / Hz:F3} " +
                $"frame_p50_ms={Percentile(latency, 50):F3} frame_p99_ms={Percentile(latency, 99):F3} " +
                $"send_lag_p50_ms={Percentile(_lag, 50):F3} send_lag_p99_ms={Percentile(_lag, 99):F3} send_lag_max_ms={_lag[^1]:F3}");
        }

        static double Percentile(double[] sorted, int percent) => sorted.Length == 0
            ? double.NaN : sorted[(sorted.Length * percent + 99) / 100 - 1];
    }
}
