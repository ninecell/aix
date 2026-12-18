using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

// 每个客户端独占一条顺序连接。连接丢失时不重试，避免对方已经执行过的修改被重复提交。
namespace ProcessLab;

internal sealed class Endpoint : IDisposable
{
    private readonly Ledger? _local;
    private readonly Process? _child;
    private readonly Stream? _stream;
    private readonly byte[] _packet = new byte[Header.Size + 128 * Ledger.CommandBytes];
    private readonly Timer? _watch;
    private long _started;
    private bool _launched;
    private volatile bool _timedOut;
    private int _expectedExit;
    private bool _ready;
    private bool _disposed;
    private int _request;
    internal int Version { get; }
    internal int Pid => _child?.Id ?? Environment.ProcessId;
    internal int Service { get; }

    internal Endpoint(string mode, int version, int count, int service)
    {
        Version = version;
        Service = service;
        int core = service == 3 ? 12 : (version == 1 ? 4 : 8) + 2 * (service - 1);
        if (mode == "local")
        {
            _local = new Ledger(count, version);
            return;
        }
        _child = new Process();
        try
        {
            _stream = Launch(mode, count, core);
            _watch = new Timer(Watch, null, 500, 500);
            Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
            var hello = Header.Read(_stream);
            Interlocked.Exchange(ref _started, 0);
            Lab.Require(hello == new Header(Op.Ready, Pid, version), "Wrong worker identity");
            _ready = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Stream Launch(string mode, int count, int core)
    {
        var name = "aix-" + Guid.NewGuid().ToString("N");
        using var listener = mode == "tcp" ? new TcpListener(IPAddress.Loopback, 0) : null;
        var pipe = listener == null ? new NamedPipeServerStream(name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 65536, 65536) : null;
        if (listener != null)
        {
            listener.Start(1);
            name = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        }
        var exe = Path.Combine(AppContext.BaseDirectory, "..", $"v{Version}", OperatingSystem.IsWindows() ? "Lab.exe" : "Lab");
        _child!.StartInfo = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            ArgumentList = { "worker", mode, name, count.ToString(), core.ToString() }
        };
        try
        {
            _launched = _child.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return Connect(listener, pipe, timeout.Token).GetAwaiter().GetResult();
        }
        catch
        {
            pipe?.Dispose();
            throw;
        }
    }

    private static async Task<Stream> Connect(TcpListener? listener, NamedPipeServerStream? pipe, CancellationToken token)
    {
        if (pipe != null)
        {
            await pipe.WaitForConnectionAsync(token);
            return pipe;
        }
        var client = await listener!.AcceptTcpClientAsync(token);
        client.NoDelay = true;
        return client.GetStream();
    }

    // 同步管道没有通用的读超时。超时只终止本次创建的实验子进程，不推断请求没有执行。
    private void Watch(object? state)
    {
        var started = Interlocked.Read(ref _started);
        if (started == 0 || Stopwatch.GetElapsedTime(started).TotalSeconds < 10) return;
        if (Interlocked.CompareExchange(ref _started, 0, started) != started) return;
        _timedOut = true;
        try { _child?.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { _stream?.Dispose(); }
    }

    private string Identity()
    {
        return $"service={Service} version={Version} pid={Pid} request={_request}";
    }

    internal int Update(ReadOnlySpan<byte> data)
    {
        return _local != null ? _local.Apply(data) : Exchange(Op.Update, data);
    }

    internal int Exchange(Op op, ReadOnlySpan<byte> data, Action? onReceived = null)
    {
        var stream = _stream ?? throw new InvalidOperationException("Remote operation required");
        if (op == Op.Exit) _expectedExit = 42;
        var request = new Header(op, ++_request, data.Length);
        Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
        try
        {
            var frame = _packet.AsSpan(0, Header.Size + data.Length);
            MemoryMarshal.Write(frame, in request);
            data.CopyTo(frame[Header.Size..]);
            stream.Write(frame);
            if (op == Op.Delay)
            {
                CheckReply(Header.Read(stream), Op.Received);
                onReceived?.Invoke();
                new Header(Op.Continue, request.Id, 0).Send(stream);
            }
            return CheckReply(Header.Read(stream), op);
        }
        catch (IOException e)
        {
            var reason = _timedOut ? "timeout" : "disconnect";
            throw new IOException($"Request failed, outcome unknown: {Identity()} reason={reason}", e);
        }
        finally { Interlocked.Exchange(ref _started, 0); }
    }

    private int CheckReply(Header reply, Op op)
    {
        if (reply.Op != op || reply.Id != _request) throw new InvalidDataException($"Unexpected reply: {Identity()}");
        return reply.Value;
    }

    internal byte[] Save(int size)
    {
        if (_local != null) return _local.Bytes.ToArray();
        Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
        try
        {
            new Header(Op.Save, ++_request, 0).Send(_stream!);
            Lab.Require(CheckReply(Header.Read(_stream!), Op.Save) == size, "Wrong snapshot size");
            var bytes = new byte[size];
            _stream!.ReadExactly(bytes);
            return bytes;
        }
        catch (IOException e) { throw new IOException($"Snapshot failed: {Identity()}", e); }
        finally { Interlocked.Exchange(ref _started, 0); }
    }

    internal int Restore(byte[] bytes, bool reject)
    {
        var op = reject ? Op.Reject : Op.Restore;
        Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
        try
        {
            new Header(op, ++_request, bytes.Length).Send(_stream!);
            _stream!.Write(bytes);
            return CheckReply(Header.Read(_stream!), op);
        }
        catch (IOException e) { throw new IOException($"Restore failed: {Identity()}", e); }
        finally { Interlocked.Exchange(ref _started, 0); }
    }

    internal long PrivateBytes()
    {
        if (_child == null) return 0;
        _child.Refresh();
        return _child.PrivateMemorySize64;
    }

    public void Dispose()
    {
        if (_child == null || _disposed) return;
        _disposed = true;
        try
        {
            if (!_launched) return;
            if (_ready && !_child.HasExited && _stream != null && !_timedOut)
            {
                Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
                try { new Header(Op.Stop, 0, 0).Send(_stream); } catch (IOException) { }
            }
            if (!_child.WaitForExit(_ready ? 3000 : 0))
            {
                try { _child.Kill(); } catch (InvalidOperationException) { }
                if (!_child.WaitForExit(3000)) throw new TimeoutException($"Worker still alive: {Identity()}");
                if (_ready) throw new TimeoutException($"Worker did not stop: {Identity()}");
            }
            if (_ready && !_timedOut && _child.ExitCode != _expectedExit)
                throw new InvalidOperationException($"Unexpected worker exit: {Identity()} code={_child.ExitCode}");
        }
        finally
        {
            if (_watch != null)
            {
                using var done = new ManualResetEvent(false);
                if (_watch.Dispose(done)) done.WaitOne();
            }
            _stream?.Dispose();
            _child.Dispose();
        }
    }
}
