using Xunit;

using Aix.Hosting.Configs;

namespace Aix.Hosting.Tests;

// Manifest.Load: 段名 = 节点类型, 每段一个 assemblies 全路径名单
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
    public void 装载_段名就是节点类型_各段名单读全()
    {
        var file = WriteTemp("""
            [game]
            assemblies = ["D:/apps/game.dll", "D:/apps/common.dll"]

            [login]
            assemblies = ["D:/apps/login.dll"]
            """);

        var manifests = Manifest.Load(file);

        Assert.Equal(2, manifests.Count);
        Assert.Equal(["D:/apps/game.dll", "D:/apps/common.dll"], manifests["game"].Assemblies);
        Assert.Equal(["D:/apps/login.dll"], manifests["login"].Assemblies);
        Assert.Equal("game", manifests["game"].Name);
    }

    [Fact]
    public void 装载_段里没配名单键_报键不存在()
    {
        var file = WriteTemp("""
            [game]
            something-else = 1
            """);

        // 没配 assemblies 键, 先炸的是 Conf 侧的"路径不存在"
        var e = Assert.ThrowsAny<Exception>(() => Manifest.Load(file));
        Assert.Contains("game.assemblies", e.Message);
    }

    [Fact]
    public void 装载_名单是空的_报没配程序集()
    {
        var file = WriteTemp("""
            [game]
            assemblies = []
            """);

        var e = Assert.Throws<Exception>(() => Manifest.Load(file));
        Assert.Contains("no assemblies configured for game", e.Message);
    }
}
