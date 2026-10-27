using Aix.Cli.Commands;
using Xunit;

namespace Aix.Cli.Tests;

public class DiscoverTests
{
    // 扫描目标 = 测试工程输出目录;夹具命令类(见本文件底部)就编译在测试 dll 里,
    // 所以断言先用 DllPath 过滤出"本 dll 里的命令",不受同目录其他 dll 影响
    private static string TestDir =>
        Path.GetDirectoryName(typeof(DiscoverTests).Assembly.Location)!;

    private static List<CommandInfo> ScanMine() =>
        Discover.Scan(TestDir)
            .Where(kv => string.Equals(kv.Value.DllPath, typeof(DiscoverTests).Assembly.Location,
                StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Value)
            .ToList();

    private static CommandInfo Find(string name) =>
        ScanMine().Single(c => c.Name == name);

    [Fact]
    public void 扫描_本dll里的命令全部找到且不多不少()
    {
        var names = ScanMine().Select(c => c.Name).ToHashSet();
        Assert.Equal(["start-demo", "bare"], names);
    }

    [Fact]
    public void 扫描_名字来自构造参数_描述来自命名参数()
    {
        var cmd = Find("start-demo");
        Assert.Equal("演示命令", cmd.Desc);
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+CmdFull", cmd.TypeName);
        Assert.Equal(typeof(DiscoverTests).Assembly.Location, cmd.DllPath,
            ignoreCase: true);
    }

    [Fact]
    public void 扫描_选项的数据类型取自属性类型()
    {
        // DataType 记属性声明所用的类型名,bool 即开关(不带值);没写 Desc 的注解由解码侧补 ""。
        // 选项在扫描侧按名字排序:声明序 node/port/debug,出来是 debug/node/port
        var cmd = Find("start-demo");
        Assert.Equal(
        [
            new OptionInfo("debug") { DataType = "bool" },
            new OptionInfo("node") { Desc = "节点名" },
            new OptionInfo("port") { DataType = "int" },
        ], cmd.Options);
    }

    [Fact]
    public void 扫描_无选项命令得到空选项表()
    {
        var cmd = Find("bare");
        Assert.Equal("", cmd.Desc);
        Assert.Empty(cmd.Options);
    }

    [Fact]
    public void 扫描_抽象命令类被忽略()
    {
        var names = ScanMine().Select(c => c.Name);
        Assert.DoesNotContain("abstract-cmd", names);
    }

    [Fact]
    public void 扫描_空目录不报错也不产出命令()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 空目录自身没有 dll;结果里只可能是 exe 旁扫出的内建命令
            var scan = Discover.Scan(dir);
            Assert.DoesNotContain(scan.Values, c =>
                c.DllPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void 扫描_内建命令来自exe旁目录()
    {
        var scan = Discover.Scan(TestDir);
        Assert.Contains(scan.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        Assert.Contains(scan.Values, c => c.TypeName == "Aix.Cli.Commands.Version");
    }

    // ---------- 夹具:只活在本测试 dll 里的样例命令 ----------

    [Command("start-demo", Desc = "演示命令")]
    private sealed class CmdFull
    {
        [Option("node", Desc = "节点名")]
        public string Node { get; set; } = "";

        [Option("port")]
        public int Port { get; set; }

        [Option("debug")]
        public bool Debug { get; set; }

        // 无 [Option]:普通属性不该进选项表
        public string? Plain { get; set; }
    }

    [Command("bare")]
    private sealed class CmdBare;

    [Command("abstract-cmd")]
    private abstract class CmdAbstract;
}
