using System.Net;
using System.Net.Http.Json;
using System.Text;
using Aix.Cmd;
using Aix.Hosting.Builtin;
using Aix.Http;
using Aix.Service.Messaging;
using Serve = Aix.Service.Service;
using Xunit;

namespace Aix.Hosting.Tests;

public class AdminArgumentTests
{
    [Fact]
    public async Task 命令行_未给节点名或命令时本地拒绝()
    {
        var admin = new Commands.Admin(new CommandContext([]));
        var error = await Assert.ThrowsAsync<UsageException>(() => admin.Run(["player", "list"]));
        Assert.Equal("expected --node=<node> before the admin command", error.Message);
        error = await Assert.ThrowsAsync<UsageException>(() => admin.Run(["--node=demo"]));
        Assert.Equal("expected an admin command after --node", error.Message);
    }
}

[Collection(nameof(BootNode))]
public class AdminTests(BootNode node)
{
    [Fact]
    public async Task 管理口_原样传参_区分协议错误与命令退出码_停止后端口可复用()
    {
        var target = Serve.GetReference<AdminConsole>()!;
        var port = BootNode.FreePort();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(5)
        };
        var server = new HttpServer(new ServerOption(Port: port));
        try
        {
            server.Start(target);
            await CheckProtocol(client);
            using var response =
                await client.PostAsJsonAsync("/", new[] { "probe", "a b", "", "--id=7", "--id=9" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AdminResponse>();
            Assert.NotNull(result);
            Assert.Equal(7, result.ExitCode);
            Assert.Equal("a b||--id=7|--id=9", result.Output);
            Assert.Equal("details", result.Error);
            var duplicate = new HttpServer(new ServerOption(Port: port));
            try
            {
                Assert.Throws<HttpListenerException>(() => duplicate.Start(target));
            }
            finally
            {
                await duplicate.Stop();
            }
        }
        finally
        {
            await server.Stop().WaitAsync(TimeSpan.FromSeconds(5));
        }

        using var next = new HttpListener();
        next.Prefixes.Add($"http://127.0.0.1:{port}/");
        next.Start();
    }

    private sealed class AdminContext(Core.IServiceReference self) : Service.IServiceContext
    {
        public Core.IServiceIdentity Identity => Self.Identity;
        public Core.IServiceReference Self { get; } = self;
    }

    [Fact]
    public async Task 同一管理端口不能重复监听_原节点仍能响应()
    {
        var duplicate = new AdminConsole();
        var target = Serve.GetReference<AdminConsole>();
        Assert.NotNull(target);
        duplicate.Setup(new AdminContext(target));
        try
        {
            var init = await duplicate.Init(new InitRequest());
            Assert.False(init.Ok);
            Assert.StartsWith($"Cannot listen on admin port {node.Port}: ", init.Error);
        }
        finally
        {
            await duplicate.Stop(new StopRequest());
        }

        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var response = await client.PostAsJsonAsync($"http://127.0.0.1:{node.Port}/", new[] { "probe", "original" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AdminResponse>();
        Assert.Equal("original", result?.Output);
    }

    [Fact]
    public async Task 停止监听_不等管理邮箱中尚未完成的命令()
    {
        var target = Serve.GetReference<AdminConsole>()!;
        var port = BootNode.FreePort();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AppContext.SetData("SampleBoot.Started", started);
        AppContext.SetData("SampleBoot.Release", release);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        var server = new HttpServer(new ServerOption(Port: port));
        try
        {
            server.Start(target);
            var request = client.PostAsJsonAsync($"http://127.0.0.1:{port}/", new[] { "probe", "hold" });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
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
            release.TrySetResult();
            AppContext.SetData("SampleBoot.Started", null);
            AppContext.SetData("SampleBoot.Release", null);
            await server.Stop();
        }
    }

    private static async Task CheckProtocol(HttpClient client)
    {
        using var get = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
        using var missing = await client.PostAsJsonAsync("/other", new[] { "probe" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var plain = await client.PostAsync("/", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plain.StatusCode);
        foreach (var body in new[] { "{", "{}", "{\"args\":[]}", "{\"args\":[null]}", "{\"args\":[1]}", "[]", "[null]", "[1]" })
        {
            using var response =
                await client.PostAsync("/", new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var large = await client.PostAsJsonAsync("/", new[] { new string('x', 65537) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
    }

    [Fact]
    public async Task 节点管理口_实际执行样例命令()
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var response = await client.PostAsJsonAsync($"http://127.0.0.1:{node.Port}/", new[] { "probe", "node" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AdminResponse>();
        Assert.NotNull(result);
        Assert.Equal(7, result.ExitCode);
        Assert.Equal("node", result.Output);
    }
}
