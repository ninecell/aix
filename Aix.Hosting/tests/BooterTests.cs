using Xunit;
using Aix.Alc;
using Aix.Core;
using Aix.Core.Service;
using Aix.Hosting;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;

namespace Aix.Hosting.Tests;

// Booter: 从配置到起服务的启动链端到端。
// Configure 的配置是整个进程共用一份(同一个配置文件装第二遍会报错), 所以整条链只能起一遍, 只放一条端到端
public class BooterTests
{
    public BooterTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public async Task 启动到喊停_装载编排起服务走通_依赖在前()
    {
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
                                                                   adminPort = 8500
                                                                   manifest = "manifest.toml"
                                                                   """);
        // SampleBoot 里有编排器(服务桶只报 sample.Agent)
        // 和一对服务(sample.Agent 依赖 sample.Counter)
        File.WriteAllText(Path.Combine(dir, "manifest.toml"), """
                                                              [apps]
                                                              boot = ["apps/SampleBoot.dll"]
                                                              """);

        // 正路是 aix 入口先扫描登记名册(Aix.Run), 再进 Booter 按清单装载; 这里直构 Booter, 扫描自己做
        Metadata.Scan([dir]);

        Configure.Load(dir, "conf/node.toml");
        // 正路是 Server.Start 的 PrepareConfig:配好 Logger 再进 Booter;
        // 这里直构 Booter, Logger 用测试进程统一配好的那份默认(见 TestSetup 的 TestLog)
        TestLog.Ensure();
        var booter = new Booter(dir, "boot");

        // 全链:装载 → 扫 [Service] 登记 → 找编排器 → Orchestrate → 依赖补全、按累计权重排序 → 逐个起服务。
        // Run 起完会挂住等停止信号:等两个服务都构造过,再喊停,唤醒它走收尾
        var run = booter.Run();
        try
        {
            // boot 中途炸了也让轮询立刻退出,把原始异常抛出来,别烧满 10 秒只报超时;
            // 等构造顺序和两个业务服务的 Reference 都落账再做断言(构造先于 Reference.GetOrAdd)
            await WaitFor(() => (TryOrder()?.Count == 2 && Reference.All().Count(r => r.Kind.StartsWith("sample.")) == 2) || run.IsFaulted);
            if (run.IsFaulted) await run;

            // 是否参与热更只看服务的类位于哪一侧, 没有按服务关闭热更的开关:
            // 样例 dll 装在可回收加载上下文里, 它的服务会换版; 框架自带的两个内置服务在默认加载上下文里, 不会
            var references = Reference.All();
            var business = references.Where(r => r.Kind.StartsWith("sample.")).ToList();
            var framework = references.Where(r => !r.Kind.StartsWith("sample.")).ToList();
            Assert.Equal(["sample.Agent", "sample.Counter"], business.Select(r => r.Kind).Order());
            Assert.Equal(["Aix.AdminConsole", "Aix.ServiceManager"], framework.Select(r => r.Kind).Order());
            Assert.All(business, r => Assert.True(r.Reloadable, r.Kind));
            Assert.All(framework, r => Assert.False(r.Reloadable, r.Kind));
        }
        finally
        {
            StopGate.Stop("test");
        }

        var code = await run;

        Assert.Equal(0, code);
        Assert.NotNull(Assemblies.Get("SampleBoot"));

        // 服务桶只报了 sample.Agent:它依赖的 sample.Counter 被依赖补全拉起,且排在它前面。
        // sample.Hub 在登记表里但没人报、没人依赖:登记不等于起(见样例的 Hub.cs)
        // (服务实例的构造顺序记在样例的 BootOrder.Order 里,测试不引用样例工程,用反射读)
        Assert.Equal(["sample.Counter", "sample.Agent"], TryOrder());
    }

    // 样例的启动顺序表:装载完成前拿不到,返回 null 让轮询等下一拍
    private static List<string>? TryOrder()
    {
        return (List<string>?)Assemblies.Get("SampleBoot")
            ?.GetType("SampleBoot.BootOrder")
            ?.GetProperty("Order")
            ?.GetValue(null);
    }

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
