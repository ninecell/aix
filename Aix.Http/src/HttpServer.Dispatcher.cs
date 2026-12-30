using System.Collections.Specialized;
using System.Net;
using Aix.Core;
using Aix.Logging;

namespace Aix.Http;

public partial class HttpServer
{
    // 依次接收和处理请求，直到服务器停止或监听器关闭。
    private async Task RunLoop(IServiceReference owner)
    {
        var stop = _stopping.Token;
        // 分块请求没有预告长度，多读一个字节才能区分刚好到上限和越界。
        var buffer = new byte[_options.MaxBodySize + 1];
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
                _logger.Error(e, "Failed to accept HTTP request");
                if (!_listener.IsListening) return;
                await Task.Delay(100, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }

            await Handle(http, owner, buffer, stop);
        }
    }

    // 处理一次请求并写回响应，读写超时、读写失败或服务器停止时中断连接。
    // 说明：读取请求、等待服务响应和写回响应分别计时。WaitAsync 等待超时后，仍会尝试写回 504。
    private async Task Handle(HttpListenerContext http, IServiceReference owner, byte[] buffer, CancellationToken stop)
    {
        var response = http.Response;
        // 客户端断开或停服时，部分平台在 Abort 前仍可能发出响应头，不能默认应答成功。
        response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(RequestTimeout);
        // HttpListener 的流不一定能中断已经发起的读写，取消时还要断开连接。
        await using var registration = deadline.Token.Register(() => Abort(response));
        try
        {
            var reply = await Process(http.Request, owner, buffer, deadline);
            deadline.Token.ThrowIfCancellationRequested();
            deadline.CancelAfter(RequestTimeout);
            await WriteResponse(http, reply, deadline.Token);
            response.Close();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (deadline.IsCancellationRequested) return;
            _logger.Warn(e, "Failed to read or write HTTP response");
            Abort(response);
        }
    }

    // 中断当前响应，连接已关闭等异常只记入日志。
    private void Abort(HttpListenerResponse response)
    {
        try
        {
            response.Abort();
        }
        catch (Exception e)
        {
            _logger.Warn(e, "Failed to abort HTTP response");
        }
    }

    // 校验请求后转给服务处理，返回服务回信或错误响应。
    // 说明：正文超限返回 413，读到末尾时长度与声明不符或缺少请求地址返回 400，这些请求都不会转给服务。
    private async Task<HttpResponse> Process(HttpListenerRequest request, IServiceReference owner, byte[] buffer,
        CancellationTokenSource deadline)
    {
        var token = deadline.Token;
        if (request.ContentLength64 > _options.MaxBodySize)
            return HttpResponse.Error(HttpStatusCode.RequestEntityTooLarge, "Request body too large.");

        var count = await request.InputStream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
        if (count > _options.MaxBodySize)
            return HttpResponse.Error(HttpStatusCode.RequestEntityTooLarge, "Request body too large.");
        if (request.ContentLength64 >= 0 && count != request.ContentLength64)
            return HttpResponse.Error(HttpStatusCode.BadRequest, "Incomplete request body.");
        if (request.Url is null || request.RawUrl is null)
            return HttpResponse.Error(HttpStatusCode.BadRequest, "Invalid request URL.");

        token.ThrowIfCancellationRequested();
        var message = new HttpRequest
        {
            Method = request.HttpMethod,
            RawUrl = request.RawUrl,
            Path = request.Url.AbsolutePath,
            Query = new NameValueCollection(request.QueryString),
            Headers = new NameValueCollection(request.Headers),
            // 每个循环会复用 buffer，不能让后一个请求覆盖服务仍在使用的原文。
            Body = buffer.AsSpan(0, count).ToArray()
        };
        // 读取、服务回信和写回分别计时，避免读完请求后没有时间发送 504。
        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        try
        {
            return await Dispatch(owner, message).WaitAsync(RequestTimeout, token);
        }
        catch (TimeoutException)
        {
            return HttpResponse.Error(HttpStatusCode.GatewayTimeout, "Service timed out.");
        }
    }

    // 将请求转给指定服务，返回服务回信或由异常转换的错误响应。
    // 说明：owner.Request 直接抛出 TimeoutException 时返回 504。运行时已转为 CallException 的超时按一般错误返回 500。
    // 注意：内存不足异常继续向外抛出。
    // 注意：服务器停止或等待超时后，服务调用仍可能继续，因此这里也要处理稍后发生的异常。
    private async Task<HttpResponse> Dispatch(IServiceReference owner, HttpRequest message)
    {
        try
        {
            return await owner.Request(message, RequestTimeout);
        }
        catch (TimeoutException)
        {
            return HttpResponse.Error(HttpStatusCode.GatewayTimeout, "Service timed out.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _logger.Error(e, "HTTP request failed");
            return HttpResponse.Error(HttpStatusCode.InternalServerError, "Internal server error.");
        }
    }

    // 将服务返回的状态码、响应头和正文写回客户端。
    // 说明：状态码为 204、205 或 304 时不发送正文，也不根据正文设置类型和长度。
    private static async Task WriteResponse(HttpListenerContext http, HttpResponse reply, CancellationToken token)
    {
        var response = http.Response;
        response.StatusCode = (int)reply.Status;
        foreach (var (name, value) in reply.Headers) response.Headers[name] = value;

        if (reply.Status is HttpStatusCode.NoContent or HttpStatusCode.NotModified or HttpStatusCode.ResetContent)
            return;

        response.ContentType = reply.ContentType;
        response.ContentLength64 = reply.Body.Length;
        // HEAD 不发送正文，但应声明对应 GET 响应的正文字节数。
        if (http.Request.HttpMethod != HttpMethod.Head.Method && reply.Body.Length != 0)
            await response.OutputStream.WriteAsync(reply.Body, token);
    }
}
