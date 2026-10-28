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
    public void 扫描_动作来自方法_参数即选项()
    {
        var cmd = Find("start-demo");
        // 动作名=C# 方法名,按名字排序;[Action(true)] 标记默认动作
        Assert.Equal(
            [("Boom", false), ("Kickoff", false), ("Run", true)],
            cmd.Actions.Select(a => (a.Name, a.Default)));

        var run = cmd.Actions.Single(a => a.Name == "Run");
        Assert.Equal("默认动作", run.Desc);
        // 参数即选项:名字/类型来自参数声明,描述来自 [Desc],没写由解码侧补 "";
        // 参数在扫描侧按名字排序:声明序 node/port/debug,出来是 debug/node/port
        Assert.Equal(
            [("debug", "", "bool"), ("node", "节点名", "string"), ("port", "", "int")],
            run.Args.Select(a => (a.Name, a.Desc, a.Type)));
    }

    [Fact]
    public void 扫描_无参数动作得到空参数表()
    {
        var cmd = Find("bare");
        Assert.Equal("", cmd.Desc);
        var action = Assert.Single(cmd.Actions);
        Assert.Empty(action.Args);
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

        // Help 的动作无参数:命令清单从 Context 读,不在签名里
        var help = scan.Values.Single(c => c.TypeName == "Aix.Cli.Commands.Help");
        var action = Assert.Single(help.Actions);
        Assert.Empty(action.Args);
    }

    [Fact]
    public void 扫描_同一程序集两份拷贝不误报重名()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 部署目录里也放着一份 aix.dll:exe 旁已扫过同名同类,第二份拷贝该跳过而不是报重名
            File.Copy(Path.Combine(TestDir, "aix.dll"), Path.Combine(dir, "aix.dll"));
            var scan = Discover.Scan(dir);
            Assert.Contains(scan.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------- 夹具:只活在本测试 dll 里的样例命令(扫描+执行两用,须 public 可构造) ----------

    [Command("start-demo", Desc = "演示命令")]
    public sealed class CmdFull(Context ctx) : CommandBase(ctx)
    {
        [Action(true, Desc = "默认动作")]
        public int Run([Desc("节点名")] string node = "game", int port = 3600, bool debug = false)
        {
            Context.WriteLine($"run node={node} port={port} debug={debug}");
            return 0;
        }

        [Action(false, Desc = "踢人下线")]
        public Task<int> Kickoff(int userid)
        {
            Context.WriteLine($"kickoff {userid}");
            return Task.FromResult(0);
        }

        // 演示运行错:动作执行中抛异常,由 Aix.Run 兜底收口
        [Action(false)]
        public int Boom() => throw new InvalidOperationException("boom");
    }

    [Command("bare")]
    public sealed class CmdBare(Context ctx) : CommandBase(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    [Command("abstract-cmd")]
    private abstract class CmdAbstract;
}
