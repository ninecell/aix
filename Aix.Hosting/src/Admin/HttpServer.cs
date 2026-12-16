using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Admin;

// 只接收本机的管理请求。命令交给服务邮箱串行执行，不在监听线程上调用服务方法。
internal sealed class HttpServer
{
    private const int WorkerCount = 8;
    private const int MaxBodyBytes = 64 * 1024;
    private static readonly ILogger Log = Logger.Create<HttpServer>();
    private static readonly JsonSerializerOptions RequestOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Command([property: JsonPropertyName("args")] string[]? Args);

    private readonly int _port;
    private readonly Reference _target;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lifetime = new();
    // Request 超时不会从邮箱撤掉消息。超过等待时间的命令也占名额，直到邮箱真正取走它。
    private readonly Dictionary<AdminRequest, long> _pending = [];
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    private Task? _workers;
    private Task? _shutdown;

    internal HttpServer(int port, Reference target)
    {
        _port = port;
        _target = target;
    }

    internal void Start()
    {
        lock (_lifetime)
        {
            if (_workers is not null || _shutdown is not null)
                throw new InvalidOperationException("The admin HTTP server can only be started once.");

            // 不把 Init 的 Context.Current 带到后台，否则 Request 会被当成服务自调用。
            using var flow = ExecutionContext.SuppressFlow();
            try
            {
                _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
                _listener.Start();
            }
            catch
            {
                CloseListener();
                _stopping.Dispose();
                _shutdown = Task.CompletedTask;
                throw;
            }

            // 每个循环处理完一个请求才接下一个，慢客户端不会让后台任务无限增长。
            var workers = new Task[WorkerCount];
            for (var i = 0; i < workers.Length; i++)
                workers[i] = Task.Run(RunLoop);
            _workers = Task.WhenAll(workers);
        }
    }

    internal Task Stop()
    {
        lock (_lifetime)
            return _shutdown ??= Shutdown();
    }

    private async Task Shutdown()
    {
        using (_stopping)
        {
            _stopping.Cancel();
            _pending.Clear();
            CloseListener();
            if (_workers is not null) await _workers.ConfigureAwait(false);
        }
    }

    private void CloseListener()
    {
        try
        {
            _listener.Close();
        }
        catch (Exception e)
        {
            Log.Error(e, "Failed to close the admin HTTP listener");
        }
    }

    private async Task RunLoop()
    {
        var stop = _stopping.Token;
        // 分块请求没有预告长度，多读一个字节才能区分刚好到上限和越界。
        var buffer = new byte[MaxBodyBytes + 1];
        while (!stop.IsCancellationRequested)
        {
            HttpListenerContext http;
            try
            {
                http = await _listener.GetContextAsync();
            }
            catch (Exception) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to accept an admin HTTP request");
                if (!_listener.IsListening) return;
                await Task.Delay(100, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }

            await Handle(http, buffer, stop);
        }
    }

    private async Task Handle(HttpListenerContext http, byte[] buffer, CancellationToken stop)
    {
        var response = http.Response;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromMinutes(1));
        // HttpListener 的流不一定能中断已经发起的读写，取消时还要断开连接。
        using var registration = deadline.Token.Register(() => Abort(response));
        try
        {
            var (status, reply) = await Process(http.Request, buffer, deadline.Token);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(reply);
            response.StatusCode = status;
            if (status == 405) response.Headers[HttpResponseHeader.Allow] = "POST";
            if (status != 200) response.KeepAlive = false;
            response.ContentType = "application/json; charset=utf-8";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, deadline.Token);
            response.Close();
        }
        catch (Exception e)
        {
            if (deadline.IsCancellationRequested) return;
            Log.Warn(e, "Failed to read or write an admin HTTP request");
            Abort(response);
        }
    }

    private static void Abort(HttpListenerResponse response)
    {
        try
        {
            response.Abort();
        }
        catch (Exception e)
        {
            Log.Warn(e, "Failed to abort an admin HTTP response");
        }
    }

    private async Task<(int, AdminResponse)> Process(HttpListenerRequest request, byte[] buffer, CancellationToken token)
    {
        if (request.RawUrl != "/") return Error(404, "Not found.");
        if (request.HttpMethod != "POST") return Error(405, "Only POST is supported.");
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) ||
            !string.Equals(contentType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            return Error(415, "Expected application/json.");
        if (request.ContentLength64 > MaxBodyBytes) return Error(413, "Request body exceeds 64 KiB.");

        var count = await request.InputStream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
        if (count > MaxBodyBytes) return Error(413, "Request body exceeds 64 KiB.");
        if (request.ContentLength64 >= 0 && count != request.ContentLength64)
            return Error(400, "Incomplete request body.");

        string[]? args;
        try
        {
            args = JsonSerializer.Deserialize<Command>(buffer.AsSpan(0, count), RequestOptions)?.Args;
        }
        catch (JsonException)
        {
            return Error(400, "Invalid JSON command.");
        }

        if (args is not { Length: > 0 } || Array.Exists(args, static arg => arg is null))
            return Error(400, "Expected a non-empty array of strings in 'args'.");

        token.ThrowIfCancellationRequested();
        var message = new AdminRequest { Args = args };
        lock (_lifetime)
        {
            if (_pending.Count >= WorkerCount || _stopping.IsCancellationRequested)
                return Error(503, "Admin service busy or stopping.");
            _pending.Add(message, System.Diagnostics.Stopwatch.GetTimestamp());
        }
        return await Dispatch(message).WaitAsync(token);
    }

    // 超时前还没轮到的命令不应在客户端退出后才开始执行。
    internal bool TryBegin(AdminRequest request)
    {
        lock (_lifetime)
            return _pending.Remove(request, out var start) && !_stopping.IsCancellationRequested &&
                   System.Diagnostics.Stopwatch.GetElapsedTime(start) < CommandTimeout;
    }

    // Stop 不能等邮箱回信。HTTP 停止等待后，迟到的调用异常仍由这里处理。
    private async Task<(int, AdminResponse)> Dispatch(AdminRequest message)
    {
        try
        {
            var reply = await _target.Request(message, CommandTimeout);
            return (200, reply);
        }
        catch (Exception e)
        {
            Log.Error(e, "Admin command failed");
            return e switch
            {
                CallException { Code: CallException.Timeout } => Error(504, "Admin command timed out."),
                CallException { Code: CallException.Unavailable } => Error(503, "Admin service unavailable."),
                _ => Error(500, "Admin command failed.")
            };
        }
    }

    private static (int, AdminResponse) Error(int status, string message) => (status, new AdminResponse(false, message));
}
