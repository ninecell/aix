using System.Net;
using Aix.Core;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Http;

// HTTP 请求交给所属服务处理，监听循环只负责网络收发。
public partial class HttpServer
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private readonly ServerOption _options;

    private readonly Lock _lifetime = new();
    private readonly HttpListener _listener = new();
    private readonly ILogger _logger;

    private readonly CancellationTokenSource _stopping = new();
    private Task? _shutdown;
    private Task? _workers;

    public HttpServer(ServerOption options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Workers);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxBodySize);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(options.MaxBodySize, Array.MaxLength);
        _options = options;
        _logger = LoggerFactory.Create($"HttpServer<{options.Port}>");
    }

    // owner: 该 HttpServer 所属服务
    // 所有网络消息将会发送给该服务处理
    public void Start(IServiceReference owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_lifetime)
        {
            if (_workers is not null || _shutdown is not null)
                throw new InvalidOperationException("The HTTP server can only be started once.");

            _logger.Info("Starting HTTP server at {address}", _options.Address());
            using var flow = ExecutionContext.SuppressFlow();
            try
            {
                _listener.Prefixes.Add($"http://{_options.Address()}/");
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
            var workers = new Task[_options.Workers];
            for (var i = 0; i < workers.Length; i++)
                workers[i] = Task.Run(() => RunLoop(owner));
            _workers = Task.WhenAll(workers);
        }
    }

    public Task Stop()
    {
        lock (_lifetime)
        {
            return _shutdown ??= Shutdown();
        }
    }

    private async Task Shutdown()
    {
        using (_stopping)
        {
            await _stopping.CancelAsync();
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
            _logger.Error(e, "Failed to close the HTTP listener");
        }
    }
}
