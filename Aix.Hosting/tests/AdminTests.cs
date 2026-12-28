using System.Net;
using System.Net.Http.Json;
using System.Text;
using Aix.Alc;
using Aix.Cmd;
using Aix.Conf;
using Aix.Hosting.Builtin;
using Aix.Http;
using Aix.Service.Messaging;
using Serve = Aix.Service.Service;
using Xunit;

namespace Aix.Hosting.Tests;

// 管理命令缺少必要参数时，应在读取节点配置和发送请求之前报错。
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

// 通过实际监听的管理端口检查命令执行、错误响应和端口释放。
[Collection(nameof(BootNode))]
public class AdminTests(BootNode node)
{
    [Fact]
    public async Task 管理口_原样传参_区分协议错误与命令退出码_停止后端口可复用()
    {
        // 共享测试节点已启动管理控制台，另开端口不会占用节点原有的监听。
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

    // 为独立创建的管理控制台提供已启动服务的身份和引用。
    private sealed class AdminContext(Core.IServiceReference self) : Service.IServiceContext
    {
        public Core.IServiceIdentity Identity => Self.Identity;
        public Core.IServiceReference Self { get; } = self;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 管理服务退出必须释放监听_无论是否先停止(bool stopFirst)
    {
        var admin = new AdminConsole();
        // 共享节点的管理控制台在全部测试结束后才退出。
        admin.Setup(new AdminContext(Serve.GetReference<AdminConsole>()!));
        var port = BootNode.FreePort();
        var timeout = TimeSpan.FromSeconds(5);
        var config = Config.Space("main");
        try
        {
            config.Set("node.adminPort", port);
            Assert.True((await admin.Init(new InitRequest())).Ok);
            if (stopFirst) Assert.True((await admin.Stop(new StopRequest()).WaitAsync(timeout)).Ok);
            await admin.Exit(new ExitRequest()).WaitAsync(timeout);
            using var next = new HttpListener();
            next.Prefixes.Add($"http://127.0.0.1:{port}/");
            next.Start();
        }
        finally
        {
            config.Set("node.adminPort", node.Port);
            await admin.Stop(new StopRequest()).WaitAsync(timeout);
        }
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
        // 请求发给共享节点中已启动的管理控制台，关闭额外的监听不应等待命令执行完。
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

    // 检查管理端口能否根据请求路径、方法、内容类型和请求体返回相应错误。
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
    public async Task 节点管理口_实际执行样例命令_返回后可回收命令环境()
    {
        var before = ContextRegistry.List().Select(c => c.Id).ToHashSet();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var response = await client.PostAsJsonAsync($"http://127.0.0.1:{node.Port}/", new[] { "probe", "node" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AdminResponse>();
        Assert.NotNull(result);
        Assert.Equal(7, result.ExitCode);
        Assert.Equal("node", result.Output);
        var scope = Assert.Single(ContextRegistry.List(), c => !before.Contains(c.Id) && c.Name == "admin probe");
        Assert.Equal(0, scope.ActiveAccesses);
        for (var i = 0; i < 15 && ContextRegistry.GetInfo(scope.Id)?.State != ContextState.Unloaded; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(20);
        }
        Assert.Equal(ContextState.Unloaded, ContextRegistry.GetInfo(scope.Id)?.State);
    }
}
