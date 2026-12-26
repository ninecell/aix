using Xunit;

using Aix.Hosting.Configs;

namespace Aix.Hosting.Tests;

// 检查清单中的公共库和节点应用能否正确分组，以及文件路径是否按清单所在目录解析。
public class ManifestTests
{
    // 将清单写入临时目录，返回清单文件的绝对路径。
    private static string WriteTemp(string toml)
    {
        var path = Path.Combine(TempDir.Create(), "manifest.toml");
        File.WriteAllText(path, toml);
        return path;
    }

    // 计算相对路径在清单所在目录下对应的绝对路径。
    // 说明：测试传入的清单文件由 WriteTemp 创建，一定有父目录。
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

        // 缺少 [apps] 时由配置读取过程报错，必须指出缺失的段名。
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
        // 只有当前目录与清单目录不同，才能发现误用当前目录解析路径的问题。
        Assert.NotEqual(Path.GetFullPath(Directory.GetCurrentDirectory()), Under(file, "."));

        var manifest = Manifest.Load(file);

        Assert.Equal([Under(file, "libs/db.dll")], manifest.Libs["db"]);
        Assert.Equal([Under(file, "apps/game.dll"), Under(file, "../shared/common.dll")], manifest.Apps["game"]);
    }

    [Fact]
    public void 装载_绝对路径不补全_只规范写法()
    {
        // 路径中保留 .. 以检查规范化结果。用单引号包住路径，避免 Windows 的反斜杠被当作转义符。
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
        // 若不提前拒绝空路径，它会被错误地解析为清单所在目录。
        var file = WriteTemp("""
            [apps]
            game = [""]
            """);

        var e = Assert.Throws<Exception>(() => Manifest.Load(file));
        Assert.Contains("manifest [apps] game: empty assembly path", e.Message);
    }
}
