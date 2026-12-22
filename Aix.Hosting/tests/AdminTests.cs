using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Aix.Cmd;
using Aix.Core;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Hosting.Admin;
using Xunit;

namespace Aix.Hosting.Tests;

public class AdminTests
{
    [Fact]
    public async Task 命令行_未给节点名或命令时本地拒绝()
    {
        var admin = new Commands.Admin(new CommandContext([]));
        var error = await Assert.ThrowsAsync<UsageException>(() => admin.Run(["player", "list"]));
        Assert.Equal("expected --name=<node> before the admin command", error.Message);
        error = await Assert.ThrowsAsync<UsageException>(() => admin.Run(["--name=demo"]));
        Assert.Equal("expected an admin command after --name", error.Message);
    }

    [Service("Tests.AdminTarget")]
    private sealed class Target : ServiceBase
    {
        internal static readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AdminResponse> Admin(AdminRequest request)
        {
            if (request.Args is ["hold"])
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }

            return new AdminResponse(false, "details") { ExitCode = 7, Output = string.Join('|', request.Args) };
        }
    }

    [Fact]
    public async Task 管理口_原样传参_区分协议错误与命令退出码_停止后端口可复用()
    {
        TestLog.Ensure();
        var target = Services.New<Target>();
        var port = FreePort();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(5)
        };
        var server = new HttpServer(port, target);
        try
        {
            server.Start();
            await CheckProtocol(client);
            using var response =
                await client.PostAsJsonAsync("/", new { args = new[] { "a b", "", "--id=7", "--id=9" } });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AdminResponse>();
            Assert.NotNull(result);
            Assert.Equal(7, result.ExitCode);
            Assert.Equal("a b||--id=7|--id=9", result.Output);
            Assert.Equal("details", result.Error);
            var duplicate = new HttpServer(port, target);
            try
            {
                Assert.Throws<HttpListenerException>(() => duplicate.Start());
            }
            finally
            {
                await duplicate.Stop();
            }
        }
        finally
        {
            await server.Stop().WaitAsync(TimeSpan.FromSeconds(5));
            await target.Stop("test");
        }

        using var next = new HttpListener();
        next.Prefixes.Add($"http://127.0.0.1:{port}/");
        next.Start();
    }

    [Fact]
    public async Task 停止监听_不等管理邮箱中尚未完成的命令()
    {
        TestLog.Ensure();
        var target = Services.New<Target>(Identity.Of("busy"));
        var port = FreePort();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        var server = new HttpServer(port, target);
        try
        {
            server.Start();
            var request = client.PostAsJsonAsync($"http://127.0.0.1:{port}/", new { args = new[] { "hold" } });
            await Target.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await server.Stop().WaitAsync(TimeSpan.FromSeconds(3));
            try
            {
                using var response = await request.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.False(response.IsSuccessStatusCode);
            }
            catch (HttpRequestException)
            {
                // 关闭监听会中断尚未发回响应的连接。
            }
        }
        finally
        {
            Target.Release.TrySetResult();
            await server.Stop();
            await target.Stop("test");
        }
    }

    private static async Task CheckProtocol(HttpClient client)
    {
        using var get = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
        using var missing = await client.PostAsJsonAsync("/other", new { args = new[] { "test" } });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var plain = await client.PostAsync("/", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plain.StatusCode);
        foreach (var body in new[] { "{", "{}", "{\"args\":[]}", "{\"args\":[null]}", "{\"args\":[1]}" })
        {
            using var response =
                await client.PostAsync("/", new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var large = await client.PostAsJsonAsync("/", new { args = new[] { new string('x', 65537) } });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
