using System.Net;
using System.Net.Sockets;
using System.Text;
using Aix.Core;
using Xunit;

namespace Aix.Http.Tests;

// 通过本机连接验证请求转交、响应内容、错误处理和停服行为。
public sealed class HttpServerTests
{
    // 用测试提供的处理函数模拟接收请求并回信的服务。
    private sealed class Target(Func<HttpRequest, Task<HttpResponse>> handle) : IServiceReference
    {
        public IServiceIdentity Identity => throw new NotSupportedException();
        public void Send(IRequest request) => throw new NotSupportedException();

        // 把请求交给测试函数，并核对请求和回信的类型。
        // 说明：模拟服务不自行计时，回信时机和异常由测试函数控制。
        public async Task<T> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse
        {
            IResponse response = await handle(Assert.IsType<HttpRequest>(request));
            return Assert.IsType<T>(response);
        }
    }

    // 返回系统分配的临时端口号，避免测试依赖固定端口。
    // 注意：返回时端口已释放，启动服务器前仍可能被其他进程占用。
    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    // 在本机启动服务器并执行客户端测试，结束后等待服务器关闭。
    // 说明：只用一个监听循环，确保连续请求复用同一读取缓冲区。
    private static async Task Run(Func<HttpRequest, Task<HttpResponse>> handle, Func<HttpClient, Task> test,
        int maxBodySize = 65536)
    {
        var port = FreePort();
        var server = new HttpServer(new ServerOption(Port: port, Workers: 1, MaxBodySize: maxBodySize));
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(5)
        };
        server.Start(new Target(handle));
        try
        {
            await test(client);
        }
        finally
        {
            await server.Stop().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    // 让服务收到请求后暂不回信，停服仍应在三秒内完成，客户端不能收到成功响应。
    [Fact]
    public async Task 停服_不等待仍未回信的服务_重复关闭可等待同一任务()
    {
        var port = FreePort();
        var server = new HttpServer(new ServerOption(Port: port, Workers: 1));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<HttpResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        server.Start(new Target(_ =>
        {
            started.TrySetResult();
            return reply.Task;
        }));
        try
        {
            var pending = client.PostAsync($"http://127.0.0.1:{port}/", null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var stopping = server.Stop();
            Assert.Same(stopping, server.Stop());
            await stopping.WaitAsync(TimeSpan.FromSeconds(3));
            try
            {
                using var response = await pending.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.False(response.IsSuccessStatusCode);
            }
            catch (HttpRequestException)
            {
                // 关闭监听时连接也可能直接断开。
            }
        }
        finally
        {
            reply.TrySetResult(HttpResponse.Text("late"));
            await server.Stop().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    // 用多字节字符区分字节数和字符数，确保客户端能按声明的长度读回完整文本。
    [Fact]
    public Task 文本_中文按字节数写回_保留自定义头()
    {
        const string text = "收到通知 ✓";
        return Run(_ => Task.FromResult(HttpResponse.Text(text, HttpStatusCode.Accepted).WithHeader("X-Result", "ok")),
            async client =>
            {
                using var response = await client.GetAsync("/notify");
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
                Assert.Equal("text/plain; charset=utf-8", response.Content.Headers.ContentType?.ToString());
                Assert.Equal(Encoding.UTF8.GetByteCount(text), response.Content.Headers.ContentLength);
                Assert.Equal(text, await response.Content.ReadAsStringAsync());
                Assert.Equal("ok", Assert.Single(response.Headers.GetValues("X-Result")));
            });
    }

    // 连续发送两次请求后，第一次的二进制正文和同名查询参数仍应完整保留。
    [Fact]
    public Task 原始请求转给指定服务_请求体不被下一次请求覆盖()
    {
        var requests = new List<HttpRequest>();
        byte[] bytes = [0, 1, 255, 128];
        return Run(request =>
        {
            requests.Add(request);
            return Task.FromResult(new HttpResponse { Body = request.Body });
        }, async client =>
        {
            using var put = new HttpRequestMessage(HttpMethod.Put, "/a?key=x&key=y") { Content = new ByteArrayContent(bytes) };
            put.Headers.Add("X-Trace", "abc");
            using var first = await client.SendAsync(put);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal("application/octet-stream", first.Content.Headers.ContentType?.MediaType);
            Assert.Equal(bytes, await first.Content.ReadAsByteArrayAsync());
            using var second = await client.PostAsync("/b", new StringContent("next"));
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(2, requests.Count);
            Assert.Equal("PUT", requests[0].Method);
            Assert.Equal("/a?key=x&key=y", requests[0].RawUrl);
            Assert.Equal("/a", requests[0].Path);
            var values = requests[0].Query.GetValues("key");
            Assert.NotNull(values);
            Assert.Equal(["x", "y"], values);
            Assert.Equal("abc", requests[0].Headers["x-trace"]);
            Assert.Equal(bytes, requests[0].Body);
        }, maxBodySize: 4);
    }

    // 服务拒绝请求时，客户端应直接收到 405、允许的方法列表和原始错误对象。
    [Fact]
    public Task 错误响应_不二次序列化_允许的方法由业务决定()
    {
        return Run(_ => Task.FromResult(HttpResponse.Error(HttpStatusCode.MethodNotAllowed, "GET only.")
            .WithHeader("Allow", "GET, HEAD")), async client =>
        {
            using var response = await client.PostAsync("/", null);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Equal(["GET", "HEAD"], response.Content.Headers.Allow);
            Assert.Equal("{\"Error\":\"GET only.\"}", await response.Content.ReadAsStringAsync());
        });
    }

    // 即使服务提供了正文，这些响应也不应发送正文；HEAD 仍应声明对应的字节数。
    [Theory]
    [InlineData("HEAD", HttpStatusCode.OK)]
    [InlineData("GET", HttpStatusCode.NoContent)]
    [InlineData("GET", HttpStatusCode.NotModified)]
    [InlineData("GET", HttpStatusCode.ResetContent)]
    public Task 不发送响应体(string method, HttpStatusCode status)
    {
        return Run(_ => Task.FromResult(HttpResponse.Text("中文", status)), async client =>
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), "/");
            using var response = await client.SendAsync(request);
            Assert.Equal(status, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
            if (method == "HEAD") Assert.Equal(6, response.Content.Headers.ContentLength);
        });
    }

    // 用多出一个字节的请求验证边界：无论是否分块，都应在转交服务前拒绝。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task 请求体超限_返回413且不调用服务(bool chunked)
    {
        var calls = 0;
        return Run(_ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponse());
        }, async client =>
        {
            using var post = new HttpRequestMessage(HttpMethod.Post, "/") { Content = new StringContent("12345") };
            post.Headers.TransferEncodingChunked = chunked;
            using var response = await client.SendAsync(post);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal(0, calls);
        }, maxBodySize: 4);
    }

    // 验证服务直接抛出 TimeoutException 时返回 504，普通异常返回 500，响应正文不泄露异常消息。
    [Theory]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    [InlineData(true, HttpStatusCode.GatewayTimeout)]
    public Task 服务调用异常_转换为错误状态且不泄露详情(bool timeout, HttpStatusCode status)
    {
        return Run(_ => throw (timeout ? new TimeoutException("private") : new Exception("private")), async client =>
        {
            using var response = await client.GetAsync("/");
            Assert.Equal(status, response.StatusCode);
            Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
        });
    }
}
