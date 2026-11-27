using Xunit;

using Aix.Hosting.Configs;

namespace Aix.Hosting.Tests;

// Manifest.Load: [libs] 组名到路径清单, [apps] 节点类型到路径清单;
// 相对路径按 manifest 文件所在目录补成全路径, 绝对路径不补全、只规范写法
public class ManifestTests
{
    // 测试往临时目录写 toml(参照 Conf 测试的做法), 目录命名见 TestSetup 的 TempDir
    private static string WriteTemp(string toml)
    {
        var path = Path.Combine(TempDir.Create(), "manifest.toml");
        File.WriteAllText(path, toml);
        return path;
    }

    // 相对条目补全后应得的值: manifest 所在目录下的规范全路径
    // (WriteTemp 写出的是全路径文件, 一定有所在目录, ! 不会落空)
    private static string Under(string file, string rel) => Path.GetFullPath(rel, Path.GetDirectoryName(file)!);

    [Fact]
    public void 装载_apps各节点名单读全()
    {
        var file = WriteTemp("""
            [apps]
            game = ["apps/game.dll", "apps/common.dll"]
            login = ["apps/login.dll"]
            """);

        var manifest = Manifest.Load(file);

        // libs 不写就是空
        Assert.Empty(manifest.Libs);
        Assert.Equal([Under(file, "apps/game.dll"), Under(file, "apps/common.dll")], manifest.Apps["game"]);
        Assert.Equal([Under(file, "apps/login.dll")], manifest.Apps["login"]);
    }

    [Fact]
    public void 装载_libs各组读全()
    {
        var file = WriteTemp("""
            [libs]
            db = ["libs/db.dll", "libs/MySqlConnector.dll"]
            pathfind = ["libs/navmesh.dll"]

            [apps]
            game = ["apps/game.dll"]
            """);

        var manifest = Manifest.Load(file);

        Assert.Equal([Under(file, "libs/db.dll"), Under(file, "libs/MySqlConnector.dll")], manifest.Libs["db"]);
        Assert.Equal([Under(file, "libs/navmesh.dll")], manifest.Libs["pathfind"]);
        Assert.Equal([Under(file, "apps/game.dll")], manifest.Apps["game"]);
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

    [Fact]
    public void 装载_相对路径按manifest所在目录补全()
    {
        var file = WriteTemp("""
            [libs]
            db = ["libs/db.dll"]

            [apps]
            game = ["apps/game.dll", "../shared/common.dll"]
            """);
        // 前提钉住: 当前目录不是 manifest 所在目录, 按当前目录补全的写法在这里会对不上
        Assert.NotEqual(Path.GetFullPath(Directory.GetCurrentDirectory()), Under(file, "."));

        var manifest = Manifest.Load(file);

        Assert.Equal([Under(file, "libs/db.dll")], manifest.Libs["db"]);
        Assert.Equal([Under(file, "apps/game.dll"), Under(file, "../shared/common.dll")], manifest.Apps["game"]);
    }

    [Fact]
    public void 装载_绝对路径不补全_只规范写法()
    {
        // 本机格式的绝对路径(Windows 带盘符, 其余平台以 / 开头), 故意带 ".." 段:
        // 结果是规范化后的同一位置, 不挂到 manifest 目录下。
        // TOML 单引号字面量串里反斜杠不转义, Windows 路径可以原样写进去
        var abs = Path.Combine(Path.GetTempPath(), "elsewhere", "sub", "..", "game.dll");
        var file = WriteTemp($"""
            [apps]
            game = ['{abs}']
            """);

        Assert.Equal([Path.GetFullPath(abs)], Manifest.Load(file).Apps["game"]);
    }

    [Fact]
    public void 装载_空条目_报错()
    {
        // 空串补全出来是 manifest 所在目录本身, 不拦的话要到装载时才炸
        var file = WriteTemp("""
            [apps]
            game = [""]
            """);

        var e = Assert.Throws<Exception>(() => Manifest.Load(file));
        Assert.Contains("manifest [apps] game: empty assembly path", e.Message);
    }
}
