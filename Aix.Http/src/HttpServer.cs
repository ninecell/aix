using System.Net;
using Aix.Core;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Http;

// 接收 HTTP（Hypertext Transfer Protocol）请求，转给指定服务处理并写回响应。
public partial class HttpServer
{
    // 读取请求、等待服务回信和写回响应各自的超时时间。
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    // 指定监听地址、并发处理数量和请求正文上限。
    private readonly ServerOption _options;

    // 保护监听器启动和关闭操作的锁。
    private readonly Lock _lifetime = new();
    // 负责在指定地址接收请求的监听器。
    private readonly HttpListener _listener = new();
    private readonly ILogger _logger;

    // 通知各监听循环停止接收请求，并中断正在处理的连接。
    private readonly CancellationTokenSource _stopping = new();
    // 记录首次停止操作，供后续调用等待同一次关闭。
    private Task? _shutdown;
    // 所有监听循环都退出后完成的任务。
    private Task? _workers;

    // 按指定选项创建服务器，调用 Start 后才开始监听。
    public HttpServer(ServerOption options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Workers);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxBodySize);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(options.MaxBodySize, Array.MaxLength);
        _options = options;
        _logger = LoggerFactory.Create($"HttpServer<{options.Port}>");
    }

    // 开始监听并把有效请求交给 owner 指向的服务处理。
    // 注意：同一实例只能启动一次。监听启动失败或调用 Stop 后，即使尚未接收请求也不能再启动。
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

    // 停止监听并返回所有监听循环退出后完成的任务。
    // 说明：重复调用返回同一个任务。
    // 注意：停止时会中断正在处理的连接，不等待已收到请求的服务回信。
    public Task Stop()
    {
        lock (_lifetime)
        {
            return _shutdown ??= Shutdown();
        }
    }

    // 中断连接并等待监听循环退出，不等待服务完成已收到的请求。
    private async Task Shutdown()
    {
        using (_stopping)
        {
            await _stopping.CancelAsync();
            CloseListener();
            if (_workers is not null) await _workers.ConfigureAwait(false);
        }
    }

    // 关闭监听器，失败时记录错误以便继续清理。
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
