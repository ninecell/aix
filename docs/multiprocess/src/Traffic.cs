using System.Buffers.Binary;
using System.Diagnostics;

// 以完整的两次服务调用为暂停点。只允许一个调用方，切换路由时所有旧请求均已回复。
namespace ProcessLab;

internal sealed class Traffic(Endpoint[] routes, Heartbeat monitor) : IDisposable
{
    private readonly ManualResetEventSlim _warm = new();
    private readonly ManualResetEventSlim _confirmed = new();
    private readonly ManualResetEventSlim _received = new();
    private int _beatsBefore;
    internal int Beats { get; private set; }
    private readonly ManualResetEventSlim _drained = new();
    private readonly ManualResetEventSlim _resume = new();
    private readonly byte[] _data = new byte[Ledger.CommandBytes];
    private volatile bool _pause, _stop, _delay;
    private Thread? _thread;
    private Exception? _failure;
    internal Endpoint[] Routes { get; private set; } = routes;
    internal int Count { get; private set; }
    internal long PausedAt { get; private set; }
    internal long FirstAfter { get; private set; }

    internal void Open()
    {
        _thread = new Thread(Produce) { IsBackground = true };
        _thread.Start();
        Wait(_warm);
    }

    internal void Pause(bool delay)
    {
        if (delay)
        {
            _delay = true;
            Wait(_received);
        }
        PausedAt = Stopwatch.GetTimestamp();
        _beatsBefore = monitor.Count;
        _pause = true;
        if (delay) _confirmed.Set();
        Wait(_drained);
    }

    internal void Resume(Endpoint[] next)
    {
        Routes = next;
        _resume.Set();
        if (_thread?.Join(15000) != true) throw new TimeoutException("Resumed traffic timed out");
        Check();
    }

    public void Dispose()
    {
        _stop = true;
        _confirmed.Set();
        _resume.Set();
        if (_thread?.Join(15000) == false) throw new TimeoutException("Traffic did not stop");
        _warm.Dispose();
        _confirmed.Dispose();
        _received.Dispose();
        _drained.Dispose();
        _resume.Dispose();
    }

    private void Wait(ManualResetEventSlim signal)
    {
        if (!signal.Wait(15000)) throw new TimeoutException("Traffic barrier timed out");
        Check();
    }

    private void Check()
    {
        if (_failure != null) throw new InvalidOperationException("Traffic failed", _failure);
    }

    private void Produce()
    {
        try
        {
            Lab.Pin(14);
            while (!_pause && !_stop)
            {
                Pair(_delay);
                if (Count == 256) _warm.Set();
            }
            _drained.Set();
            if (!_resume.Wait(30000)) throw new TimeoutException("Waiting for new routes");
            if (_stop) return;
            Pair(false);
            Beats = monitor.Count - _beatsBefore;
            FirstAfter = Stopwatch.GetTimestamp();
            for (var i = 1; i < 256; i++) Pair(false);
        }
        catch (Exception e)
        {
            _failure = e;
            _warm.Set();
            _received.Set();
            _drained.Set();
        }
    }

    private void ConfirmPause()
    {
        _received.Set();
        Wait(_confirmed);
    }

    private void Pair(bool delayed)
    {
        var pair = Routes;
        for (int i = 0; i < pair.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(_data, Count + 1 + i * 7);
            if (delayed && i == 0) pair[i].Exchange(Op.Delay, _data, ConfirmPause);
            else pair[i].Update(_data);
        }
        Count++;
    }
}

// 独立服务保持原进程、原连接；只统计交接期间实际完成的工作，不把存活当作可用。
internal sealed class Heartbeat : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _stop;
    private int _count;
    private Exception? _failure;
    internal int Count => Volatile.Read(ref _count);
    internal Endpoint Worker { get; }

    internal Heartbeat(Endpoint worker)
    {
        Worker = worker;
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            Lab.Pin(0);
            var bytes = new byte[Ledger.CommandBytes];
            while (!_stop)
            {
                Lab.Require(Worker.Update(bytes) == 1001 + _count, "Heartbeat state changed");
                Interlocked.Increment(ref _count);
            }
        }
        catch (Exception e) { _failure = e; }
    }

    public void Dispose()
    {
        _stop = true;
        if (!_thread.Join(15000)) throw new TimeoutException("Heartbeat did not stop");
        if (_failure != null) throw new InvalidOperationException("Heartbeat failed", _failure);
    }
}
