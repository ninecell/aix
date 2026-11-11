using Xunit;
using Aix.Core;
using Aix.Hosting;
using Aix.Hosting.Booting;
using Aix.Hosting.Configs;
using Aix.Hosting.Loading;
using Aix.Logging;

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
        // toml 里路径用正斜杠, 反斜杠会被当成转义
        var boot = Samples.Boot.Replace('\\', '/');

        var dir = TempDir.Create();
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
        File.WriteAllText(Path.Combine(dir, "manifest.toml"), $"""
                                                               [apps]
                                                               boot = ["{boot}"]
                                                               """);

        Configure.Load(dir, "conf/node.toml");
        // 正路是 Server.Start 的 PrepareConfig:配好 Logger 再进 Booter;
        // 这里直构 Booter,自己用默认值把 Logger 配上(和 Server 的兜底同款)
        Logger.Config(LoggerSection.Default);
        var booter = new Booter(dir, "boot");

        // 全链:装载 → 扫 [Service] 登记 → 找编排器 → Orchestrate → 闭包拉起、按累计权重排序 → 逐个起服务。
        // Run 起完会挂住等停止信号:等两个服务都构造过,再喊停,唤醒它走收尾
        var run = booter.Run();
        // boot 中途炸了也让轮询立刻退出,把原始异常抛出来,别烧满 10 秒只报超时
        await WaitFor(() => TryOrder()?.Count == 2 || run.IsFaulted);
        if (run.IsFaulted) await run;
        StopGate.Stop("test");
        var code = await run;

        Assert.Equal(0, code);
        Assert.Contains("SampleBoot", AppAssemblies.RunningGroups);

        // 服务桶只报了 sample.Agent:它依赖的 sample.Counter 被闭包拉起,且排在它前面。
        // sample.Hub 在登记表里但没人报、没人依赖:登记不等于起(见样例的 Hub.cs)
        // (服务实例的构造顺序记在样例的 BootOrder.Order 里,测试不引用样例工程,用反射读)
        Assert.Equal(["sample.Counter", "sample.Agent"], TryOrder());
    }

    // 样例的启动顺序表:装载完成前拿不到,返回 null 让轮询等下一拍
    private static List<string>? TryOrder()
    {
        var asm = AppLoader.Assemblies().FirstOrDefault(a => a.GetName().Name == "SampleBoot");
        return (List<string>?)asm?.GetType("SampleBoot.BootOrder")?.GetProperty("Order")?.GetValue(null);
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
