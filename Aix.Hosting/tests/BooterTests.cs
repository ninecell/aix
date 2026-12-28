using Xunit;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;
using Aix.Hosting.Builtin;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;
using Aix.Service;
using Aix.Service.Messaging;
using Serve = Aix.Service.Service;

namespace Aix.Hosting.Tests;

// 让需要运行节点的测试共用一次启动过程。
// 说明：主配置空间由进程共享，重复加载同一配置文件会报错。
[CollectionDefinition(nameof(BootNode))]
public sealed class BootCollection : ICollectionFixture<BootNode>;

// 启动供管理命令、服务编排和重载测试共用的节点，并在所有测试结束后关闭它。
public sealed class BootNode : IAsyncLifetime
{
    // 从节点启动到退出的任务，启动提前失败时不再等待它停服。
    private Task<int>? _run;
    private IDisposable? _lifetime;
    private IDisposable? _commands;
    // 测试节点监听管理命令的端口。
    internal int Port { get; } = FreePort();
    // 测试节点启动时扫描到的程序集集合。
    // 说明：InitializeAsync 会在测试取得节点前完成赋值。
    internal Assemblies Assemblies { get; private set; } = null!;

    // 返回系统临时分配的本机端口号。
    // 注意：返回前已解除监听，不保证端口一直空闲。
    internal static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 准备示例节点的配置和程序集，启动节点并等待 Agent 出现。
    public async Task InitializeAsync()
    {
        Samples.RequireAll();
        // 只复制示例程序集，避免框架程序集与测试进程已加载的副本重名。
        // 扫描会遍历子目录，单独创建启动目录可避免读到其他测试留下的文件。
        var dir = Path.Combine(TempDir.Create(), "boot");
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        File.Copy(Samples.Boot, Path.Combine(dir, "apps", "SampleBoot.dll"), true);
        Directory.CreateDirectory(Path.Combine(dir, "conf"));
        File.WriteAllText(Path.Combine(dir, "conf", "node.toml"), $"""
                                                                   [node]
                                                                   type = "boot"
                                                                   id = 1
                                                                   name = "boot-test"
                                                                   adminPort = {Port}
                                                                   manifest = "manifest.toml"
                                                                   """);
        // 示例编排器只列出 Agent，节点必须自行补齐它依赖的 Counter。
        File.WriteAllText(Path.Combine(dir, "manifest.toml"), """
                                                              [apps]
                                                              boot = ["apps/SampleBoot.dll"]
                                                              """);

        Assemblies = Alc.Assemblies.Scan([AppContext.BaseDirectory, dir]);

        ConfigSpaces.LoadMain(dir, "conf/node.toml");
        // 测试直接启动节点，绕过了命令行入口中的日志配置。
        TestLog.Ensure();
        // 启动名、节点名称和类型各不相同，必须由 [node].type 选择编排方法。
        var booter = new Booter(dir, "node");

        // 启动任务要到停服后才结束，这里还要检查它是否因启动失败而提前结束。
        _lifetime = Assemblies.Initialize();
        _commands = Cmd.Commands.Scan(Assemblies);
        var run = booter.Run();
        var agent = new ServiceIdentity("sample.Agent", "main");
        _run = run;
        await WaitFor(() => run.IsCompleted || Serve.GetReference(agent) is not null);
        if (run.IsCompleted)
        {
            _run = null;
            await run;
            throw new InvalidOperationException("Node stopped before the tests started");
        }
    }

    // 请求节点停止并检查服务和加载上下文是否已退出。
    public async Task DisposeAsync()
    {
        using var lifetime = _lifetime;
        using var commands = _commands;
        if (_run is null) return;
        StopGate.Stop("test");
        Assert.Equal(0, await _run.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Throws<UsageException>(() => NodeAssemblies.Current);
        // 节点退出后应立即查不到活动服务，继续轮询会掩盖清理尚未完成的问题。
        Assert.Empty(RunningSamples());
        Assert.Null(Serve.GetReference<ServiceManager>());
        Assert.Null(Serve.GetReference<AdminConsole>());
        Assert.DoesNotContain(ContextRegistry.List(), c => c.InstanceId > 0 && c.State == ContextState.Active);
    }

    // 按创建顺序返回仍在运行的示例服务的加载上下文。
    internal static ContextInfo[] RunningSamples() => ContextRegistry.FindByAssembly("SampleBoot")
        .Where(c => c.InstanceId > 0 && c.State == ContextState.Active)
        .OrderBy(c => c.Id).ToArray();

    // 等待节点满足指定条件，约十秒后仍未满足则报错。
    private static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200; i++)
        {
            if (done()) return;
            await Task.Delay(50);
        }

        throw new Exception("wait timed out");
    }
}

// 检查节点启动时的依赖顺序，以及部分实例初始化失败后的清理过程。
[Collection(nameof(BootNode))]
public class BooterTests
{
    [Fact]
    public void 节点运行期间编排环境已经可以回收()
    {
        var entry = Assert.Single(ContextRegistry.List(), c => c.Name == "orchestrator:node");
        Assert.True(entry.State is ContextState.Unloading or ContextState.Unloaded);
        for (var i = 0; i < 10 && ContextRegistry.GetInfo(entry.Id)?.State != ContextState.Unloaded; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.Equal(ContextState.Unloaded, ContextRegistry.GetInfo(entry.Id)?.State);
    }

    [Fact]
    public void 启动到喊停_装载编排起服务走通_依赖在前()
    {
        // 不同服务各有一份静态字段，必须通过加载上下文的创建顺序判断哪个服务先启动。
        var business = BootNode.RunningSamples();
        Assert.Equal(["sample.Counter:main", "sample.Agent:main"], business.Select(c => c.Name));
        Assert.All(business, c => Assert.Contains(c.Assemblies, a => a.Name == "SampleBoot" && a.SourceId == c.Id));
        var framework = ContextRegistry.List().Where(c => c.InstanceId > 0 && c.Name.StartsWith("Aix."));
        Assert.Equal(["Aix.AdminConsole:main", "Aix.ServiceManager:main"], framework.Select(c => c.Name).Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 初始化中途拒绝_等失败实例退出_逆序清理已启动实例_单个拒停不阻断其余清理(bool rejectCleanup)
    {
        var events = new ConcurrentQueue<string>();
        var exiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AppContext.SetData("SampleBoot.CleanupEvents", events);
        AppContext.SetData("SampleBoot.Exiting", exiting);
        AppContext.SetData("SampleBoot.ReleaseExit", release);
        AppContext.SetData("SampleBoot.RejectCleanup", rejectCleanup);
        var timeout = TimeSpan.FromSeconds(5);
        var manager = new ServiceManager();
        var entry = new ServiceEntry("sample.Cleanup") { Amount = 3 };
        var init = manager.Init(new InitRequest { Args = [new List<ServiceEntry> { entry }] });
        try
        {
            await exiting.Task.WaitAsync(timeout);
            Assert.False(init.IsCompleted);
            Assert.Equal(["init:1", "init:2", "init:3"], events.ToArray());
            release.TrySetResult();
            if (rejectCleanup)
            {
                var errors = await Assert.ThrowsAsync<AggregateException>(() => init.WaitAsync(timeout));
                Assert.Contains("sample.Cleanup:3", errors.InnerExceptions[0].Message);
                Assert.Contains("sample.Cleanup:2", errors.InnerExceptions[1].Message);
                Assert.NotNull(Serve.GetReference(new ServiceIdentity(entry.Kind, "2")));
                Assert.Equal(["init:1", "init:2", "init:3", "exit:3", "stop:2", "stop:1", "exit:1"], events.ToArray());
            }
            else
            {
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => init.WaitAsync(timeout));
                Assert.Contains("sample.Cleanup:3", failure.Message);
                Assert.Equal(["init:1", "init:2", "init:3", "exit:3", "stop:2", "exit:2", "stop:1", "exit:1"], events.ToArray());
            }
            Assert.Null(Serve.GetReference(new ServiceIdentity(entry.Kind, "3")));
            Assert.Null(Serve.GetReference(new ServiceIdentity(entry.Kind, "1")));
        }
        finally
        {
            release.TrySetResult();
            try
            {
                await manager.Stop(new StopRequest { Reason = "test cleanup" }).WaitAsync(timeout);
            }
            finally
            {
                AppContext.SetData("SampleBoot.CleanupEvents", null);
                AppContext.SetData("SampleBoot.Exiting", null);
                AppContext.SetData("SampleBoot.ReleaseExit", null);
                AppContext.SetData("SampleBoot.RejectCleanup", null);
            }
        }
        Assert.DoesNotContain(BootNode.RunningSamples(), c => c.Name.StartsWith("sample.Cleanup:"));
    }
}
