using Xunit;

using Aix.Hosting;
using Aix.Hosting.Booting;
using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// Booter: 从配置到装载的启动链。
// Configure.Load 是进程级一次性缓存(装过就不再换文件), 所以整条链只能起一遍, 只放一条端到端
public class BooterTests
{
    public BooterTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 启动_配置到装载走通_停在未实现处()
    {
        // toml 里路径用正斜杠, 反斜杠会被当成转义
        var a = Samples.A.Replace('\\', '/');
        var b = Samples.B.Replace('\\', '/');

        var dir = TempDir.Create();
        Directory.CreateDirectory(Path.Combine(dir, "conf"));
        File.WriteAllText(Path.Combine(dir, "conf", "node.toml"), $"""
            [server]
            type = "game"
            id = 1
            name = "game-test"
            adminPort = 8500
            manifest = "manifest.toml"
            """);
        File.WriteAllText(Path.Combine(dir, "manifest.toml"), $"""
            [game]
            assemblies = ["{a}", "{b}"]
            """);

        Configure.Load(dir, "conf/node.toml");
        var booter = new Booter(dir, "game");

        // Run 的下一站还没写, 走到 NotImplementedException = 配置/清单/装载全链路都通了
        // (Run 返回 Task 但此刻同步就抛; Record.Exception 不挑返回类型)
        var e = Record.Exception(() => { booter.Run(); });
        Assert.IsType<NotImplementedException>(e);
        Assert.Contains("SampleA;SampleB", AppLoader.RunningGroups);
    }
}
