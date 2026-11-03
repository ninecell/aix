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
    public async Task 启动_配置到装载走通_停在未实现处()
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

        // Run 的下一站还没写, 走到 NotImplementedException = 配置/清单/装载/起编排服务全链路都通了
        // (Run 是 async, 异常装在返回的 Task 里, 得用 ThrowsAsync 接)
        var e = await Assert.ThrowsAsync<NotImplementedException>(() => booter.Run());
        Assert.Contains("SampleA;SampleB", AppLoader.RunningGroups);
    }
}
