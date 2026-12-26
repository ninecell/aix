using Xunit;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Cmd;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Builtin;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;
using Aix.Hosting.Reload;
using Aix.Service;
using Aix.Service.Messaging;
using Serve = Aix.Service.Service;

namespace Aix.Hosting.Tests;

// Booter: 从配置到起服务的启动链端到端。
// main 空间的配置是整个进程共用一份(同一个配置文件装第二遍会报错), 所以整条链只能起一遍
[CollectionDefinition(nameof(BootNode))]
public sealed class BootCollection : ICollectionFixture<BootNode>;

// HTTP 测试与启动顺序测试共用同一个真实节点。最后一条测试结束才关闸，顺序无关。
public sealed class BootNode : IAsyncLifetime
{
    private Task<int>? _run;
    internal int Port { get; } = FreePort();

    internal static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 在启动前一次性提供样例命令，管理请求不再重建清单。
    private static void PublishCommands()
    {
        var probe = new CommandInfo("probe", "SampleBoot.AdminProbe", "",
            [new ActionInfo("Run", "", []) { Default = true, Raw = true }]) { AsmName = "SampleBoot" };
        var root = new CommandInfo("admin", typeof(Commands.Admin).FullName!, "", []) { Children = [probe] };
        Cmd.Commands.Publish(new() { ["admin"] = root }, AssemblyRegistry.Current.Id);
    }

    public async Task InitializeAsync()
    {
        Samples.RequireAll();
        // 部署形状: 业务 dll 放在 basedir 的 apps/ 下, 框架件只有测试进程里(相当于 aix.exe 旁)那一份,
        // 所以只拷 SampleBoot.dll, 它产物目录里带着的整套 Aix.*.dll 拷贝不拷(部署约定同一个 dll 不放多份)。
        // 注意测试进程的 TPA 清单比生产大得多(测试工程的全部依赖都在里面), 名字在 TPA 里的程序集部署里另带一份扫描就报错,
        // 生产上 aix.exe 的 TPA 只有 aix 自己那几个: libs 层(Aix.Core/Hosting 等)的登记和撞名行为这里测不到。
        // basedir 用共用临时目录下的子目录: 下面要递归扫它, 不把共用目录里别的东西扫进来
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
        // SampleBoot 里有编排器(服务桶只报 sample.Agent)
        // 和一对服务(sample.Agent 依赖 sample.Counter)
        File.WriteAllText(Path.Combine(dir, "manifest.toml"), """
                                                              [apps]
                                                              boot = ["apps/SampleBoot.dll"]
                                                              """);

        // 正路是 aix 入口先扫描登记名册(Aix.Run), 再进 Booter 按清单装载; 这里直构 Booter, 扫描自己做
        Metadata.Read(typeof(Booter).Assembly.Location);
        Metadata.Scan([dir]);
        PublishCommands();

        ConfigSpaces.LoadMain(dir, "conf/node.toml");
        // 正路是 Server.Start 的 PrepareConfig:配好 LoggerFactory 再进 Booter;
        // 这里直构 Booter, LoggerFactory 用测试进程统一配好的那份默认(见 TestSetup 的 TestLog)
        TestLog.Ensure();
        var booter = new Booter(dir, "boot");

        // 全链:装载 → 扫 [ServiceDescriptor] 登记 → 找编排器 → Orchestrate → 依赖补全、按累计权重排序 → 逐个起服务。
        // Run 起完会挂住等停止信号，测试完成后由 DisposeAsync 喊停。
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

    public async Task DisposeAsync()
    {
        if (_run is null) return;
        StopGate.Stop("test");
        Assert.Equal(0, await _run.WaitAsync(TimeSpan.FromSeconds(10)));
        // Run 返回就是退出屏障；不能再靠测试轮询掩盖管理器、监听服务或业务环境仍然活着。
        Assert.Empty(RunningSamples());
        Assert.Null(Serve.GetReference<ServiceManager>());
        Assert.Null(Serve.GetReference<AdminConsole>());
        Assert.DoesNotContain(ContextRegistry.List(), c => c.Kind == ContextKind.Service && c.State == ContextState.Active);
    }

    internal static ContextInfo[] RunningSamples() => ContextRegistry.FindByAssembly("SampleBoot")
        .Where(c => c.Kind == ContextKind.Service && c.State == ContextState.Active)
        .OrderBy(c => c.Id).ToArray();

    private static async Task WaitFor(Func<bool> done)
    {
        // 10 秒(200 拍 × 50ms)还不成立就是真出事了
        for (var i = 0; i < 200; i++)
        {
            if (done()) return;
            await Task.Delay(50);
        }

        throw new Exception("wait timed out");
    }
}

[Collection(nameof(BootNode))]
public class BooterTests
{
    [Fact]
    public void 启动到喊停_装载编排起服务走通_依赖在前()
    {
        // 两个实例有独立的静态字段，不能从任意一份 SampleBoot 读取全节点的构造顺序。
        var business = BootNode.RunningSamples();
        Assert.Equal(["sample.Counter:main", "sample.Agent:main"], business.Select(c => c.Owner));
        Assert.All(business, c => Assert.Contains(c.Assemblies, a => a.Name == "SampleBoot" && a.SourceId == c.Id));
        var framework = ContextRegistry.List().Where(c => c.Kind == ContextKind.Service && c.Owner.StartsWith("Aix."));
        Assert.Equal(["Aix.AdminConsole:main", "Aix.ServiceManager:main"], framework.Select(c => c.Owner).Order());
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
        Assert.DoesNotContain(BootNode.RunningSamples(), c => c.Owner.StartsWith("sample.Cleanup:"));
    }

    [Fact]
    public async Task 业务单例_拒绝多实例和内建服务_准备失败保留旧代_成功沿用引用()
    {
        const string kind = "sample.Agent";
        var id = new ServiceIdentity(kind, "main");
        var original = Serve.GetReference(id);
        Assert.NotNull(original);
        var before = Active(kind);
        var counter = Active("sample.Counter");
        var current = AssemblyRegistry.Current;
        var reload = new Reloader(kind);
        var stale = new Reloader(kind);
        var dir = Directory.CreateTempSubdirectory("aix-reload-");
        var file = Path.Combine(dir.FullName, "SampleBoot.dll");
        Assembly[] shared = [typeof(Serve).Assembly, typeof(IService).Assembly];
        try
        {
            Assert.Throws<NotSupportedException>(() => new Reloader("sample.Cleanup"));
            Assert.Throws<NotSupportedException>(() => new Reloader("Aix.AdminConsole"));
            var multi = Candidate(2);
            await Assert.ThrowsAsync<NotSupportedException>(() => reload.Reload(multi, [file], shared));
            string[][] invalid =
            [
                [], ["sample.missing"], ["sample.Counter", "sample.missing"], ["sample.Counter", "sample.Counter"]
            ];
            foreach (var depends in invalid)
            {
                var changed = Candidate(1, depends: depends);
                await Assert.ThrowsAsync<NotSupportedException>(() => reload.Reload(changed, [file], shared));
                Assert.Equal(before.Id, Active(kind).Id);
                Assert.Same(original, Serve.GetReference(id));
            }
            var broken = Candidate(1, true);
            await Assert.ThrowsAsync<CallException>(() => reload.Reload(broken, [file], shared));
            Assert.Equal(before.Id, Active(kind).Id);
            Assert.Same(current, AssemblyRegistry.Current);

            var candidate = Candidate(1);
            await reload.Reload(candidate, [file], shared);
            var after = Active(kind);
            Assert.NotEqual(before.Id, after.Id);
            Assert.Equal(before.InstanceId, after.InstanceId);
            Assert.Equal(candidate.Get("SampleBoot")?.Guid, Assert.Single(after.Assemblies, a => a.Name == "SampleBoot").Mvid);
            var error = await Assert.ThrowsAsync<CallException>(() => stale.Reload(candidate, [file], shared));
            Assert.Contains("definition changed", error.Message);
            Assert.Equal(after.Id, Active(kind).Id);
            Assert.Equal(counter.Id, Active("sample.Counter").Id);
            Assert.Same(original, Serve.GetReference(id));
            Assert.Same(current, AssemblyRegistry.Current);
        }
        finally { dir.Delete(true); }

        static ContextInfo Active(string kind) => Assert.Single(BootNode.RunningSamples(), c => c.Owner == $"{kind}:main");

        // 同名程序集换了入口类名。旧描述配新计划、或重新从磁盘读任何一份，都无法完成交接。
        AssemblyRegistry Candidate(int amount, bool fail = false, string[]? depends = null)
        {
            var assembly = new PersistedAssemblyBuilder(new AssemblyName("SampleBoot"), typeof(object).Assembly);
            var type = assembly.DefineDynamicModule("SampleBoot").DefineType("SampleBoot.NewAgent", TypeAttributes.Public, typeof(Serve));
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var attr = typeof(ServiceDescriptorAttribute);
            type.SetCustomAttribute(new CustomAttributeBuilder(attr.GetConstructor([typeof(string)])!, [kind],
                [attr.GetProperty(nameof(ServiceDescriptorAttribute.Amount))!,
                    attr.GetProperty(nameof(ServiceDescriptorAttribute.Depends))!],
                [amount, depends ?? new[] { "sample.Counter" }]));
            if (fail)
            {
                var il = type.DefineTypeInitializer().GetILGenerator();
                il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
                il.Emit(OpCodes.Throw);
            }
            type.CreateType();
            assembly.Save(file);
            var snapshot = current.Prepare([file]);
            File.Delete(file);
            return snapshot;
        }
    }
}
