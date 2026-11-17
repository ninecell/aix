using Aix.Cli.Commands;
using Xunit;

namespace Aix.Cli.Tests;

public class DiscoverTests
{
    // 扫描目标 = 测试工程输出目录;夹具命令类(见本文件底部)就编译在测试 dll 里,
    // 所以断言先用 DllPath 过滤出"本 dll 里的命令",不受同目录其他 dll 影响
    private static string TestDir =>
        Path.GetDirectoryName(typeof(DiscoverTests).Assembly.Location)!;

    private static List<CommandInfo> ScanMine()
    {
        var (commands, _) = Discover.Scan(TestDir);
        return commands.Values
            .Where(c => string.Equals(c.DllPath, typeof(DiscoverTests).Assembly.Location,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static CommandInfo Find(string name)
    {
        return ScanMine().Single(c => c.Name == name);
    }

    [Fact]
    public void 扫描_本dll里的命令全部找到且不多不少()
    {
        var names = ScanMine().Select(c => c.Name).ToHashSet();
        Assert.Equal(["bare", "no-default", "start-demo", "words-demo"], names);
    }

    [Fact]
    public void 扫描_名字来自构造参数_描述来自命名参数()
    {
        var cmd = Find("start-demo");
        Assert.Equal("演示命令", cmd.Desc);
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+CmdFull", cmd.TypeName);
        Assert.Equal(typeof(DiscoverTests).Assembly.Location, cmd.DllPath,
            true);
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
        // Required=没有默认值,Default=默认值的字符串形式(bool 小写);
        // 参数在扫描侧按名字排序:声明序 node/port/debug,出来是 debug/node/port
        Assert.Equal(
            [
                ("debug", "", "bool", false, "false"),
                ("node", "节点名", "string", false, "game"),
                ("port", "", "int", false, "3600")
            ],
            run.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required, a.Default)));

        // kickoff 的 userid 没有默认值:必填
        var kickoff = cmd.Actions.Single(a => a.Name == "Kickoff");
        var userid = Assert.Single(kickoff.Args);
        Assert.True(userid.Required);
        Assert.Equal("", userid.Default);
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
    public void 扫描_末参string数组记入Words不进选项表()
    {
        // 末参 string[] = 动作词之后剩余裸词的兜着口:记在 Words(参数名+描述)上,
        // 不进 Args——它不是 -- 选项,绑参时也不走选项那条路
        var cmd = Find("words-demo");
        var action = Assert.Single(cmd.Actions);
        Assert.Equal(("words", "剩余词"), action.Words);
        var name = Assert.Single(action.Args);
        Assert.Equal("name", name.Name);
    }

    [Fact]
    public void 扫描_空目录不报错也不产出命令()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 空目录自身没有 dll;结果里只可能是 exe 旁扫出的内建命令
            var (commands, _) = Discover.Scan(dir);
            Assert.DoesNotContain(commands.Values, c =>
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
        var (commands, _) = Discover.Scan(TestDir);
        Assert.Contains(commands.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        Assert.Contains(commands.Values, c => c.TypeName == "Aix.Cli.Commands.Version");

        // Help 的动作收一个可选 command 参数:'aix help server' 的 server 由入口翻译成 --command 递进来
        var help = commands.Values.Single(c => c.TypeName == "Aix.Cli.Commands.Help");
        var action = Assert.Single(help.Actions);
        Assert.Equal([("command", "", "string", false, "")],
            action.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required, a.Default)));
    }

    [Fact]
    public void 扫描_子目录里的dll递归找到()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-sub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        try
        {
            // 部署目录按 libs/apps 分子目录放 dll:递归扫,不是只看根这一层
            File.Copy(Path.Combine(TestDir, "aix.dll"), Path.Combine(dir, "apps", "aix.dll"));
            var (commands, _) = Discover.Scan(dir);
            Assert.Contains(commands.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_同名dll两份拷贝时引用解析不崩()
    {
        // 部署时 libs 里会躺着一份 aix.dll(构建输出拷引用),exe 旁还有一份;
        // 本目录的测试 dll 引用 aix,解析时撞 名字→路径 表的键会崩整个扫描——pool 必须按文件名去重
        var sub = Path.Combine(TestDir, "dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sub);
        try
        {
            File.Copy(Path.Combine(TestDir, "aix.dll"), Path.Combine(sub, "aix.dll"));
            var (commands, _) = Discover.Scan(TestDir);
            Assert.Contains(commands.Values, c => c.Name == "start-demo");
        }
        finally
        {
            Directory.Delete(sub, true);
        }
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
            var (commands, _) = Discover.Scan(dir);
            Assert.Contains(commands.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_读不出元数据的dll跳过并进报告单()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-baddll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 业务侧常带原生库进部署树,坏文件同理:MLC 对它们抛 BadImageFormatException(实测),
            // 整个扫描不能因此报废——跳过、记进返回的坏 dll 清单给调用方报告
            var native = Path.Combine(dir, "native.dll");
            File.WriteAllText(native, "not a managed dll");
            var (commands, bad) = Discover.Scan(dir);
            Assert.Contains(native, bad);
            // 树里没有别的命令 dll,exe 旁内建命令照常在
            Assert.Contains(commands.Values, c => c.TypeName == "Aix.Cli.Commands.Help");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---------- 夹具:只活在本测试 dll 里的样例命令(扫描+执行两用,须 public 可构造) ----------

    [Command("start-demo", Desc = "演示命令")]
    public sealed class CmdFull(Context ctx) : Command(ctx)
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
        public int Boom()
        {
            throw new InvalidOperationException("boom");
        }
    }

    [Command("bare")]
    public sealed class CmdBare(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run()
        {
            return 0;
        }
    }

    // 两个动作都没标默认:裸调用会报"缺动作词"并附用法页(AixTests 那边的运行错场景)
    [Command("no-default", Desc = "无默认动作")]
    public sealed class CmdNoDefault(Context ctx) : Command(ctx)
    {
        [Action(false, Desc = "动作甲")]
        public int Alpha()
        {
            return 0;
        }

        [Action(false, Desc = "动作乙")]
        public int Beta()
        {
            return 0;
        }
    }

    // 末参 string[] 夹具:剩余裸词的兜着口(扫描+AixTests 执行两用)
    [Command("words-demo")]
    public sealed class CmdWords(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "回声")]
        public int Echo([Desc("名字")] string name, [Desc("剩余词")] params string[] words)
        {
            Context.WriteLine($"echo name={name} words={string.Join(",", words)}");
            return 0;
        }
    }

    [Command("abstract-cmd")]
    private abstract class CmdAbstract;
}
