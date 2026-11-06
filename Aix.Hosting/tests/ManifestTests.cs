using Xunit;

using Aix.Hosting.Configs;

namespace Aix.Hosting.Tests;

// Manifest.Load: [libs] 组名到路径清单, [apps] 节点类型到路径清单(全路径)
public class ManifestTests
{
    // 测试往临时目录写 toml(参照 Conf 测试的做法), 目录命名见 TestSetup 的 TempDir
    private static string WriteTemp(string toml)
    {
        var path = Path.Combine(TempDir.Create(), "manifest.toml");
        File.WriteAllText(path, toml);
        return path;
    }

    [Fact]
    public void 装载_apps各节点名单读全()
    {
        var file = WriteTemp("""
            [apps]
            game = ["D:/apps/game.dll", "D:/apps/common.dll"]
            login = ["D:/apps/login.dll"]
            """);

        var manifest = Manifest.Load(file);

        // libs 不写就是空
        Assert.Empty(manifest.Libs);
        Assert.Equal(["D:/apps/game.dll", "D:/apps/common.dll"], manifest.Apps["game"]);
        Assert.Equal(["D:/apps/login.dll"], manifest.Apps["login"]);
    }

    [Fact]
    public void 装载_libs各组读全()
    {
        var file = WriteTemp("""
            [libs]
            db = ["D:/libs/db.dll", "D:/libs/MySqlConnector.dll"]
            pathfind = ["D:/libs/navmesh.dll"]

            [apps]
            game = ["D:/apps/game.dll"]
            """);

        var manifest = Manifest.Load(file);

        Assert.Equal(["D:/libs/db.dll", "D:/libs/MySqlConnector.dll"], manifest.Libs["db"]);
        Assert.Equal(["D:/libs/navmesh.dll"], manifest.Libs["pathfind"]);
        Assert.Equal(["D:/apps/game.dll"], manifest.Apps["game"]);
    }

    [Fact]
    public void 装载_apps没写_报路径不存在()
    {
        var file = WriteTemp("""
            [libs]
            db = ["D:/libs/db.dll"]
            """);

        // apps 段没写, 炸的是 Conf 侧的"路径不存在"
        var e = Assert.ThrowsAny<Exception>(() => Manifest.Load(file));
        Assert.Contains("apps", e.Message);
    }

    [Fact]
    public void 装载_apps空段_报至少一个节点()
    {
        var file = WriteTemp("""
            [apps]
            """);

        var e = Assert.Throws<Exception>(() => Manifest.Load(file));
        Assert.Contains("manifest [apps] is empty", e.Message);
    }
}
