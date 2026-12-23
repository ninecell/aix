using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Aix.Alc;
using Aix.Cmd;
using Xunit;

// 这些测试共享进程级的状态(程序集名册、工作目录、环境变量、控制台流),
// 没法隔离, 关掉 xunit 的并行, 串行跑(Alc 侧测试同一理由)
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Cli.Tests;

public partial class AixTests : IDisposable
{
    // MinVer 未打 tag 时也会给出 0.0.0-aix.0 这样的合法版本号
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    // 热侧样例产物: SampleHot 不在测试进程的依赖清单里, 文件不归 Default 侧
    private static string HotDll => SampleFiles.Dll("SampleHot");

    // 部署目录: 临时目录里只放业务 dll(SampleHot.dll), 用完调用方删掉。样例的产物目录不能直接当部署目录用:
    // 它还带着 Aix.Cmd.dll(构建输出拷引用; 这个名字在 aix 的依赖清单里), 扫描会按"部署里另带了一份"报错
    private static string HotDeployDir()
    {
        var hot = HotDll;
        Assert.True(File.Exists(hot), $"sample dll not found: {hot}, build the solution first");
        var dir = Path.Combine(Path.GetTempPath(), "aix-hot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(hot, Path.Combine(dir, "SampleHot.dll"));
        return dir;
    }

    // 每条测试结束只清扫描名册；环境记录保留，按本次新增的编号断言。
    public void Dispose()
    {
        Metadata.Clear();
    }

    // 默认从测试输出目录启动，不依赖测试运行器的工作目录，也不会递归扫进整个仓库。
    private static Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args)
    {
        return RunIn(AppContext.BaseDirectory, args);
    }

    // 扫描一个进程只许做一次(启动时): 每次跑之前清场, 相当于一次新的启动
    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunIn(string dir, params string[] args)
    {
        Metadata.Clear();
        var oldDir = Directory.GetCurrentDirectory();
        var (oldOut, oldErr) = (Console.Out, Console.Error);
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        try
        {
            Directory.SetCurrentDirectory(dir);
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exitCode = await Aix.Main(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Directory.SetCurrentDirectory(oldDir);
            Console.SetOut(oldOut);
            Console.SetError(oldErr);
        }
    }

    [Fact]
    public async Task 运行_无参数打印用法并成功退出()
    {
        var (exitCode, stdout, stderr) = await Run();
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.StartsWith($"Usage: aix <command> ...{Environment.NewLine}", stdout);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("--commands=build")]
    [InlineData("--commands=build", "help")]
    [InlineData("--no-restore", "build")]
    public async Task 运行_首词是选项不寻找后面的命令(string token, string? next = null)
    {
        var (exitCode, stdout, stderr) = await Run(next is null ? [token] : [token, next]);
        Assert.Equal(Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Equal($"aix: expected a command before '{token}', try 'aix help'{Environment.NewLine}", stderr);
    }

    [Fact]
    public async Task 运行_version命令打印SemVer版本号()
    {
        var (exitCode, stdout, stderr) = await Run("version");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Matches(SemVerStart, stdout.Trim());
        // 构建元数据(+后缀,如 1.0.0+a1b2c3)不打印:版本号只到预发布段
        Assert.DoesNotContain("+", stdout);
    }

    [Theory]
    [InlineData("version", "Print", "unexpected argument 'Print'")]
    [InlineData("start-demo", "Run", "unknown action 'Run' for command 'start-demo'")]
    [InlineData("mixed-demo", "Run", "unknown sub command or action 'Run' for command 'mixed-demo'")]
    public async Task 运行_默认方法名不是动作词(string command, string word, string error)
    {
        var (code, stdout, stderr) = await Run(command, word);
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.StartsWith($"aix: {error}, try 'aix help {command}'{Environment.NewLine}", stderr);
    }

    [Fact]
    public async Task 运行_未知命令报错到stderr并以2退出()
    {
        var (exitCode, stdout, stderr) = await Run("bogus");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        // 整行就一句:错误加提示,退出码 2
        Assert.Equal($"aix: unknown command 'bogus', try 'aix help'{Environment.NewLine}", stderr);
    }

    [Fact]
    public async Task 运行_命令清单按名字排序()
    {
        var (_, stdout, _) = await Run();
        // 命令行格式 "  {name}{垫空格}{desc}",列宽自适应;命令名不含空白(扫描期拦),
        // 取缩进之后到第一个空格为止即名字,不依赖具体列宽
        var names = stdout.Split(Environment.NewLine)
            .SkipWhile(l => l != "Commands:")
            .Skip(1)
            .TakeWhile(l => l.Length > 0)
            .Select(l => l[2..].Split(' ')[0])
            .ToList();
        Assert.NotEmpty(names);
        Assert.Equal(names.OrderBy(n => n, StringComparer.Ordinal), names);
    }

    [Fact]
    public async Task 运行_默认动作用参数默认值()
    {
        // 夹具就在测试进程的默认环境里，不应再装一份测试程序集。
        var before = ContextIds();
        var (exitCode, stdout, stderr) = await Run("start-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("run node=game port=3600 debug=False", stdout);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 运行_bool开关裸给为true_等号后只认true和false()
    {
        // bool 参数是开关:不给走默认值(false),裸给 --debug 当 true,--debug=false 才是关;
        // 等号后是别的词(bool.TryParse 不认)= 敲错值,按用法错报
        var (exitCode, stdout, stderr) = await Run("start-demo", "--debug");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("debug=True", stdout);

        var (code2, out2, err2) = await Run("start-demo", "--debug=false");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("debug=False", out2);

        var (code3, out3, err3) = await Run("start-demo", "--debug=1");
        Assert.Equal(2, code3);
        Assert.Empty(out3);
        Assert.Contains("aix: invalid value '1' for option --debug, try 'aix help start-demo'", err3);
    }

    [Fact]
    public async Task 运行_动作词之后的选项键不分大小写()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff", "--USERid=7");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("kickoff 7", stdout);
    }

    [Theory]
    [InlineData("start-demo", "--NODE=x", "run", "unexpected argument 'run'")]
    [InlineData("start-demo", "--userid=7", "kickoff", "unexpected argument 'kickoff'")]
    [InlineData("mixed-demo", "--flag", "inner", "unexpected argument 'inner'")]
    [InlineData("solo-demo", "--x=3", "run", "command 'solo-demo' requires an action")]
    [InlineData("svc-demo", "--port=80", "start", "command 'svc-demo' requires a sub command")]
    [InlineData("gate-demo", "--flag", "alpha", "command 'gate-demo' requires a sub command or an action")]
    public async Task 运行_选项之后不回头选动作或子命令(string cmd, string option, string word, string error)
    {
        var (code, stdout, stderr) = await Run(cmd, option, word);
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.StartsWith($"aix: {error}, try 'aix help {cmd}'", stderr);
    }

    [Fact]
    public async Task 运行_动作返回的非零退出码原样透传()
    {
        // 动作的返回值就是退出码:同步(int)与异步(Task<int>)两条路,0 以外的数照原样传出去,不改写成 1
        var (exitCode, _, stderr) = await Run("exit-demo", "seven");
        Assert.Equal(7, exitCode);
        Assert.Empty(stderr);

        var (code2, _, err2) = await Run("exit-demo", "five");
        Assert.Equal(5, code2);
        Assert.Empty(err2);
    }

    [Fact]
    public async Task 运行_float与枚举数组参数绑定()
    {
        // 没给全走默认值(bool 默认 true);数组不给 = 空
        var (exitCode, stdout, stderr) = await Run("shape-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("flag=True ratio=0.5 colors=", stdout);

        // float 按不变文化解析;枚举数组走重复键,每个值按名字绑(大小写不敏感)
        var (code2, out2, err2) =
            await Run("shape-demo", "--flag=false", "--ratio=0.25", "--colors=red", "--colors=BLUE");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("flag=False ratio=0.25 colors=Red,Blue", out2);

        // 转不动 = 用法错
        var (code3, _, err3) = await Run("shape-demo", "--ratio=x");
        Assert.Equal(2, code3);
        Assert.Contains("invalid value 'x' for option --ratio", err3);

        var (_, page, _) = await Run("help", "shape-demo");
        Assert.Contains("(bool, default: true)", page);
        Assert.Contains("(float, default: 0.5)", page);
        Assert.Contains("(Red|Blue[], optional, repeatable)", page);
    }

    [Fact]
    public async Task 运行_默认值为null的参数可选_不给就绑null()
    {
        // 默认值写在参数上(= null):用法页标 optional 不标默认值;不给就按参数默认值绑 null,数组也不是空数组
        var (exitCode, stdout, stderr) = await Run("null-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("null note=<null> ids=<null>", stdout);

        var (_, page, _) = await Run("help", "null-demo");
        // 没写 Desc 的选项,右列从" (类型"起:比后面的 --note 行多一格空隙
        Assert.Contains("  --ids    (int[], optional, repeatable)", page);
        Assert.Contains("  --note  备注 (string, optional)", page);
    }

    [Fact]
    public async Task 运行_动作词分发并绑定选项()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff", "--userid=7");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("kickoff 7", stdout);
    }

    [Fact]
    public async Task 运行_同名重载按默认标记绑定带注解的方法()
    {
        Assert.Equal((0, $"plain run{Environment.NewLine}", ""), await Run("overload"));
        Assert.Equal((0, $"run x=5{Environment.NewLine}", ""), await Run("overload", "rUn", "--x=5"));
    }

    [Fact]
    public async Task 运行_方法名仅大小写不同也能分别调用()
    {
        Assert.Equal((0, "", ""), await Run("case-demo"));
        Assert.Equal((7, "", ""), await Run("case-demo", "Run", "--x=7"));
    }

    [Fact]
    public async Task 运行_缺必填选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        // 多动作命令的报错带动作名消歧
        Assert.Contains("aix: missing required option --userid for 'start-demo Kickoff', try 'aix help start-demo'",
            stderr);
    }

    [Fact]
    public async Task 运行_未知动作与未知选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "bogus-action");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown action 'bogus-action'", stderr);

        // 默认动作没有动作词，即使有同级动作也只用命令路径定位。
        var (code2, out2, err2) = await Run("start-demo", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.StartsWith(
            $"aix: unknown option --nope for 'start-demo', try 'aix help start-demo'{Environment.NewLine}", err2);

        // --help 不做保留选项(用户拍板"够用就行",help 命令已覆盖):没人认领就按 unknown option 报
        var (code3, _, err3) = await Run("start-demo", "--help");
        Assert.Equal(2, code3);
        Assert.Contains("unknown option --help", err3);
    }

    [Fact]
    public async Task 运行_动作抛异常按运行错一行报错退1()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "boom");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        // 一行 = 异常类型 + 消息,不带堆栈(堆栈帧以缩进的 at 开头)
        Assert.Contains("aix: InvalidOperationException: boom", stderr);
        Assert.DoesNotContain("   at ", stderr);
    }

    [Fact]
    public async Task 运行_动作异常的消息有多行_第一行仍带异常类型()
    {
        // 消息里有换行不是"问题清单"的凭据: 只有扫描问题(ScanProblemsException)才不带类型名
        var (exitCode, stdout, stderr) = await Run("start-demo", "boomlines");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        // 第一行 = 异常类型 + 消息第一行,其余行各自带 aix: 前缀
        Assert.Equal(
            ["aix: InvalidOperationException: boom line 1", "aix: boom line 2"],
            stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task 运行_异常消息带Windows行尾_输出不带多余的回车()
    {
        // 入口按 \n 切行、逐行写:消息里 \r\n 的 \r 要削掉,不然行尾多出一个回车
        var (exitCode, stdout, stderr) = await Run("crlf-boom");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        Assert.Equal(
            ["aix: InvalidOperationException: line1", "aix: line2"],
            stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        // 行尾没有多余的 \r(\r\r\n)
        Assert.DoesNotContain("\r\r", stderr);
    }

    [Fact]
    public async Task 运行_实参是派生上下文也只调用契约规定的构造函数()
    {
        string[] args = ["ctor-boom", "Run"];
        var oldDir = Directory.GetCurrentDirectory();
        try
        {
            Metadata.Clear();
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            var ctx = new Fixtures.DerivedCommandContext(args,
                new Dictionary<string, CommandInfo>(Aix.CreateContext(args).Commands,
                    StringComparer.OrdinalIgnoreCase));
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Aix.Execute(ctx));
            Assert.Equal("ctor boom", e.Message);
        }
        finally
        {
            Directory.SetCurrentDirectory(oldDir);
        }
    }

    [Fact]
    public async Task 运行_选不到动作时不执行命令构造函数()
    {
        var (code, stdout, stderr) = await Run("ctor-boom", "missing");
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.StartsWith("aix: unknown action 'missing' for command 'ctor-boom'", stderr);
    }

    [Fact]
    public async Task 运行_构造函数抛异常报真实异常()
    {
        // 造实例也走反射,异常同样被裹进 TargetInvocationException:拆开还原,
        // 报业务自己的类型与消息,不是"Exception has been thrown by ..."一句废话
        var (exitCode, stdout, stderr) = await Run("ctor-boom", "Run");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("aix: InvalidOperationException: ctor boom", stderr);
        Assert.DoesNotContain("TargetInvocationException", stderr);
    }

    [Fact]
    public async Task 运行_AIX_DEBUG时动作异常带堆栈()
    {
        Environment.SetEnvironmentVariable("AIX_DEBUG", "1");
        try
        {
            var (exitCode, _, stderr) = await Run("start-demo", "boom");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Contains("boom", stderr);
            Assert.Contains("   at ", stderr);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AIX_DEBUG", null);
        }
    }

    [Fact]
    public async Task 运行_缺动作词报错并附该命令用法()
    {
        var (exitCode, stdout, stderr) = await Run("no-default");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("command 'no-default' requires an action", stderr);
        Assert.Contains("try 'aix help no-default'", stderr);
        // 用法页跟着错误一起出来:动作清单直接列在眼前,不用再敲一次 help
        Assert.Contains("Actions:", stderr);
        Assert.Contains("Alpha", stderr);
        Assert.Contains("Beta", stderr);
    }

    [Fact]
    public async Task 运行_help带命令名打印该命令用法()
    {
        var (exitCode, stdout, stderr) = await Run("help", "start-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        var lines = stdout.Split(Environment.NewLine);
        Assert.Contains("Usage: aix start-demo [options]", lines);
        Assert.Contains("Usage: aix start-demo <action> [options]", lines);
        Assert.Contains("演示命令", lines);
        var actions = lines.SkipWhile(line => line != "Actions:").Skip(1).TakeWhile(line => line != "");
        Assert.Equal(["Boom", "BoomLines", "Kickoff"], actions.Select(line => line.TrimStart().Split(' ')[0]));
        Assert.Contains("Options for 'aix start-demo':", lines);
        Assert.Contains("Options for 'aix start-demo Kickoff':", lines);
        Assert.DoesNotContain("Run", stdout);
        // 选项行:描述、类型、必填与默认值都有
        Assert.Contains("--node", stdout);
        Assert.Contains("节点名", stdout);
        Assert.Contains("(string, default: game)", stdout);
        Assert.Contains("(int, default: 3600)", stdout);
        Assert.Contains("(bool, default: false)", stdout);
        Assert.Contains("(int, required)", stdout); // kickoff 的 userid
    }

    [Fact]
    public async Task 运行_help带未知命令名报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("help", "bogus");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command or action 'bogus'", stderr);
    }

    [Fact]
    public async Task 运行_数组参数按重复键绑定()
    {
        // 数组 = 重复键:每个 --words 一次一个值,顺序保留;不做逗号/分隔符拆分
        var (exitCode, stdout, stderr) = await Run("words-demo", "--name=n", "--words=a", "--words=b");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("echo name=n words=a,b", stdout);

        // 一个都不给 = 空数组,不是缺参(数组天然可选)
        var (code2, out2, err2) = await Run("words-demo", "--name=n");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("echo name=n words=", out2);

        // 单值也是数组:一个键一次
        var (code3, out3, err3) = await Run("words-demo", "--name=n", "--words=solo");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("echo name=n words=solo", out3);
    }

    [Fact]
    public async Task 运行_原样动作自己解释动作词之后的简写()
    {
        var (code, stdout, stderr) = await Run("gate-demo", "kick", "#42");
        Assert.Equal(0, code);
        Assert.Equal($"kickoff 42{Environment.NewLine}", stdout);
        Assert.Empty(stderr);
    }

    [Fact]
    public async Task 运行_命令自己报告用法错_按用法错退出()
    {
        var (code, stdout, stderr) = await Run("gate-demo", "kick", "#");
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.Equal($"aix: expected user id after '#', try 'aix help'{Environment.NewLine}", stderr);
    }

    [Theory]
    [InlineData("group-demo", "leaf-b", "Run")] // 唯一默认 raw：Run 本身也是数据
    [InlineData("exit-demo", "Forward", "Five")] // 显式 raw：同级动作名也是数据
    [InlineData("deep-demo", "Forward", "mid-demo")] // 同级子命令名同理
    public async Task 运行_原样尾参逐个传入并保留边界(string command, string route, string first)
    {
        string[] tail = [first, "--args=A=B", "a b", "--", "", "--args=A=B", ""];
        var (code, stdout, stderr) = await Run([command, route, .. tail]);
        Assert.Equal(Command.Ok, code);
        Assert.Empty(stderr);
        Assert.Equal(string.Concat(tail.Select(arg => $"[{arg}]{Environment.NewLine}")), stdout);
    }

    [Theory]
    [InlineData("exit-demo", null, "requires an action")]
    [InlineData("exit-demo", "--args=x", "requires an action")]
    [InlineData("exit-demo", "miss", "unknown action 'miss'")]
    [InlineData("deep-demo", null, "requires a sub command or an action")]
    [InlineData("deep-demo", "--args=x", "requires a sub command or an action")]
    public async Task 运行_未点名原样动作时不把它当作默认动作(string command, string? token, string error)
    {
        var (code, stdout, stderr) = await Run(token is null ? [command] : [command, token]);
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.Contains(error, stderr);
    }

    [Fact]
    public async Task 运行_同样的string数组签名未声明Raw时仍按选项绑定()
    {
        var (code, stdout, stderr) = await Run("exit-demo", "bound", "--args=x", "--args=");
        Assert.Equal(Command.Ok, code);
        Assert.Empty(stderr);
        Assert.Equal($"[x]{Environment.NewLine}[]{Environment.NewLine}", stdout);

        var (invalid, _, error) = await Run("exit-demo", "bound", "x");
        Assert.Equal(Command.Invalid, invalid);
        Assert.Contains("unexpected argument 'x'", error);
    }

    [Fact]
    public async Task 运行_普通动作词之后的裸词报用法错()
    {
        // 命令行只有路径段与选项:数组也走重复键,动作词之后的裸词没有去处
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff", "junk");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unexpected argument 'junk'", stderr);

        // 带数组参数的命令也一样:裸词不进数组,值只在重复键里
        var (code2, _, err2) = await Run("words-demo", "--name=n", "a");
        Assert.Equal(2, code2);
        Assert.Contains("unexpected argument 'a'", err2);
    }

    [Fact]
    public async Task 运行_标量选项重复给值报用法错()
    {
        // 重复键是数组的形态:标量只吃一次,敲多次 = 敲多了,报出来(不静默取最后一个)
        var (exitCode, _, stderr) = await Run("start-demo", "--node=a", "--node=b");
        Assert.Equal(2, exitCode);
        Assert.Contains("option --node given multiple times", stderr);
    }

    [Fact]
    public async Task 运行_help路径词与commands选项同一条通道()
    {
        // help 自己解释尾参：每个路径段可以写成裸词或 --commands=name。
        var (exitCode, stdout, stderr) = await Run("help", "--commands=words-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix words-demo [options]", stdout);
        // 命令没写 Desc:sole 页拿动作的 Desc(回声)顶上
        Assert.Contains("回声", stdout);
    }

    [Theory]
    [InlineData("group-demo", "parented", "run")]
    [InlineData("--commands=group-demo", "--commands=parented", "--commands=run")]
    [InlineData("--commands=group-demo", "parented", "--commands=run")]
    [InlineData("group-demo", "--COMMANDS=parented", "run")]
    public async Task 运行_help按输入顺序组合路径段(string first, string second, string third)
    {
        var (code, stdout, stderr) = await Run("help", first, second, third);
        Assert.Equal(Command.Ok, code);
        Assert.Empty(stderr);
        Assert.StartsWith("Usage: aix group-demo parented Run [options]", stdout);
    }

    [Fact]
    public async Task 运行_help旧command与path选项已死()
    {
        // help 的路径词走 --commands:--command(更早的翻译通道)与 --path(上一版键名)都没人认领了
        var (exitCode, _, stderr) = await Run("help", "--command=start-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        // 单动作命令只有一份选项,报错不带动作用;提示指向 help 自己的用法页(路径就是 help)
        Assert.Contains("aix: unknown option --command for 'help', try 'aix help help'", stderr);

        var (code2, _, err2) = await Run("help", "--path=start-demo");
        Assert.Equal(2, code2);
        Assert.Contains("unknown option --path", err2);
    }

    [Fact]
    public async Task 运行_help路径末段是动作给动作用法页()
    {
        // aix help server start 同款:路径最后一段落到动作,整页只说这一条动作
        var (exitCode, stdout, stderr) = await Run("help", "start-demo", "kickoff");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix start-demo Kickoff [options]", stdout);
        Assert.Contains("踢人下线", stdout);
        Assert.Contains("--userid", stdout);
        // 只含这一个动作的选项,没有 "Options for ..." 分段
        Assert.DoesNotContain("Options for", stdout);

        // 子命令下钻后再落动作也行;路径段与动作段都忽略大小写(页里用声明名)
        var (code2, out2, err2) = await Run("help", "GROUP-DEMO", "PARENTED", "RUN");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("Usage: aix group-demo parented Run [options]", out2);
    }

    [Fact]
    public async Task 运行_help路径末段对不上子命令和动作报错()
    {
        var (exitCode, _, stderr) = await Run("help", "start-demo", "bogus");
        Assert.Equal(2, exitCode);
        Assert.Contains("unknown command or action 'start-demo bogus'", stderr);
    }

    [Fact]
    public async Task 运行_help路径中间段对不上报错()
    {
        // 中间段既不是子命令也不可能是动作(只有最后一段才认动作): 整条路径按原样报出来,不附用法页
        var (exitCode, stdout, stderr) = await Run("help", "group-demo", "bogus", "x");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Equal($"aix: unknown command or action 'group-demo bogus x', try 'aix help'{Environment.NewLine}",
            stderr);
    }

    [Fact]
    public async Task 运行_单默认动作命令的页不教敲动作词()
    {
        // 整条命令就是单个默认动作:动作词永远不用敲,页里不占位也不列动作(help 自己就长这样)
        var (exitCode, stdout, stderr) = await Run("help", "help");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.StartsWith("Usage: aix help [arguments...]", stdout);
        Assert.Contains("print this usage", stdout);
        Assert.Contains("--commands", stdout);
        Assert.DoesNotContain("--args", stdout);
        Assert.DoesNotContain("ShowUsage", stdout);
    }

    [Theory]
    [InlineData("help", "ShowUsage")]
    [InlineData("build", "Run")]
    [InlineData("version", "Print")]
    [InlineData("start-demo", "Run")]
    [InlineData("group-demo", "leaf-a", "run")]
    public async Task 运行_help路径不解析默认方法名(params string[] path)
    {
        var (code, stdout, stderr) = await Run(["help", .. path]);
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.Equal($"aix: unknown command or action '{string.Join(' ', path)}', try 'aix help'{Environment.NewLine}",
            stderr);
    }

    [Fact]
    public async Task 运行_help动作的方法名作为路径词而非显式动作()
    {
        var (code, stdout, stderr) = await Run("help", "ShowUsage");
        Assert.Equal(Command.Invalid, code);
        Assert.Empty(stdout);
        Assert.Contains("unknown command or action 'ShowUsage'", stderr);
    }

    // ---------- 子命令:嵌套与 Parent 两种来路,执行/帮助/报错同一个模型 ----------

    [Fact]
    public async Task 运行_子命令下钻执行与Parent挂靠()
    {
        // 嵌套来的:命令词后跟着子命令名,逐级下钻到叶子再挑动作
        var (exitCode, stdout, stderr) = await Run("group-demo", "leaf-a");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("leaf-a run", stdout);

        // Parent 挂上的:不在根表里,只能从 group-demo 下面走到
        var (code2, out2, err2) = await Run("group-demo", "parented", "Run");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("parented run", out2);
    }

    [Fact]
    public async Task 运行_容器自己的动作与子命令并存各自可达()
    {
        // 裸敲 mixed-demo = 容器自己的默认动作;给了子命令名才下钻
        var (exitCode, stdout, _) = await Run("mixed-demo");
        Assert.Equal(0, exitCode);
        Assert.Contains("mixed run", stdout);

        var (code2, out2, err2) = await Run("mixed-demo", "inner");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("inner run", out2);
    }

    [Fact]
    public async Task 运行_有子命令但动作都不是默认的_裸敲提示二选一()
    {
        // 零词:没有默认动作可走,又有子命令可下钻,两条路都没选——报错说清"要子命令或动作",附整页(两节都列)
        var (exitCode, stdout, stderr) = await Run("gate-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: command 'gate-demo' requires a sub command or an action, try 'aix help gate-demo'{Environment.NewLine}",
            stderr);
        Assert.Contains("Sub Commands:", stderr);
        Assert.Contains("Actions:", stderr);

        // 动作词、子命令词各自可达
        var (code2, out2, err2) = await Run("gate-demo", "alpha");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("gate alpha", out2);

        var (code3, out3, err3) = await Run("gate-demo", "leaf-c");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("leaf-c run", out3);
    }

    [Fact]
    public async Task 运行_容器上敲的词既不是子命令也不是动作_报错带命令名()
    {
        // 有词、两边都对不上:报错说它是敲错的子命令或动作(不知道用户想敲哪个,两种都提)
        var (exitCode, stdout, stderr) = await Run("mixed-demo", "bogus");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: unknown sub command or action 'bogus' for command 'mixed-demo', try 'aix help mixed-demo'{Environment.NewLine}",
            stderr);
    }

    [Fact]
    public async Task 运行_子命令自带必填参数_报错带子命令路径()
    {
        // 子命令自己的参数:缺了/敲错了,定位是子命令的完整路径,提示也指向子命令的用法页
        var (exitCode, stdout, stderr) = await Run("svc-demo", "start");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains(
            $"aix: missing required option --port for 'svc-demo start', try 'aix help svc-demo start'{Environment.NewLine}",
            stderr);

        // 绑定先查参数、后查没认领的键:缺必填选项时,同一次敲错的未知选项要等必填补上才报得出来
        var (code2, out2, err2) = await Run("svc-demo", "start", "--port=80", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("aix: unknown option --nope for 'svc-demo start', try 'aix help svc-demo start'", err2);

        var (code3, out3, err3) = await Run("svc-demo", "start", "--port=80");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("svc start port=80", out3);

        // 子命令的用法页:单默认动作,选项节头不带动作名
        var (code4, page, err4) = await Run("help", "svc-demo", "start");
        Assert.Equal(0, code4);
        Assert.Empty(err4);
        Assert.Contains("Usage: aix svc-demo start [options]", page);
        Assert.Contains("Options:", page);
        Assert.Contains("(int, required)", page);
    }

    [Fact]
    public async Task 运行_三层嵌套逐级下钻()
    {
        // 下钻循环走第二轮:根 → mid-demo → leaf-d,动作在叶子上
        var (exitCode, stdout, stderr) = await Run("deep-demo", "mid-demo", "leaf-d");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("deep run", stdout);

        // help 的路径查找同样逐级走到底
        var (code2, page, err2) = await Run("help", "deep-demo", "mid-demo", "leaf-d");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("Usage: aix deep-demo mid-demo leaf-d [options]", page);

        // 中间那层对不上就停:报的是 mid-demo 的子命令,不是根的
        var (code3, _, err3) = await Run("deep-demo", "mid-demo", "bogus");
        Assert.Equal(2, code3);
        Assert.Contains("unknown sub command 'bogus' for command 'deep-demo mid-demo'", err3);
    }

    [Fact]
    public async Task 运行_单个非默认动作的命令_动作词必敲()
    {
        // 只有一个动作又不是默认:裸敲报缺动作;整页 Usage 行落 <action>。
        var (exitCode, stdout, stderr) = await Run("solo-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: command 'solo-demo' requires an action, try 'aix help solo-demo'{Environment.NewLine}", stderr);
        Assert.Contains("Usage: aix solo-demo <action> [options]", stderr);
        Assert.Contains("Actions:", stderr);
        // 只有一份选项:节头不带动作名
        Assert.Contains("Options:", stderr);
        Assert.DoesNotContain("Options for", stderr);

        // 只有一份选项,报错不带动作用
        var (code2, out2, err2) = await Run("solo-demo", "run");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("aix: missing required option --x for 'solo-demo', try 'aix help solo-demo'", err2);

        var (code3, out3, err3) = await Run("solo-demo", "run", "--x=3");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("solo x=3", out3);

        // 根清单:单动作命令不列动作清单
        var (_, list, _) = await Run("help");
        Assert.Contains("  solo-demo   单动作", list);
    }

    [Fact]
    public async Task 运行_裸敲纯分组命令提示需要子命令()
    {
        var (exitCode, stdout, stderr) = await Run("group-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: command 'group-demo' requires a sub command, try 'aix help group-demo'{Environment.NewLine}",
            stderr);
        // 用法页跟着错误一起出来:子命令清单直接列在眼前
        Assert.Contains("Sub Commands:", stderr);
    }

    [Fact]
    public async Task 运行_纯分组命令上未知词报子命令错误()
    {
        var (exitCode, stdout, stderr) = await Run("group-demo", "bogus");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: unknown sub command 'bogus' for command 'group-demo', try 'aix help group-demo'{Environment.NewLine}",
            stderr);
        Assert.Contains("Sub Commands:", stderr);
    }

    [Fact]
    public async Task 运行_help分组页区分默认动作与子命令()
    {
        var (exitCode, stdout, stderr) = await Run("help", "mixed-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        var lines = stdout.Split(Environment.NewLine);
        Assert.Contains("Usage: aix mixed-demo [options]", lines);
        Assert.Contains("Usage: aix mixed-demo <sub command> ...", lines);
        Assert.Contains("Default: 容器自己的动作", lines);
        Assert.Contains("Sub Commands:", lines);
        Assert.Contains("  inner  内层", lines);
        Assert.DoesNotContain("Actions:", stdout);
        Assert.DoesNotContain("Run", stdout);

        // 纯分组(不带动作)没有 Actions 节,只有 Sub Commands
        var (code2, out2, _) = await Run("help", "group-demo");
        Assert.Equal(0, code2);
        Assert.Contains("Sub Commands:", out2);
        Assert.DoesNotContain("Actions:", out2);
    }

    [Fact]
    public async Task 运行_help多词路径直达子命令()
    {
        var (exitCode, stdout, stderr) = await Run("help", "group-demo", "leaf-a");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.StartsWith(string.Join(Environment.NewLine,
            "Usage: aix group-demo leaf-a [options]", "叶子甲", "跑", ""), stdout);
    }

    [Fact]
    public async Task 运行_子命令的报错带完整路径()
    {
        var (exitCode, stdout, stderr) = await Run("group-demo", "leaf-a", "bogus");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith($"aix: unexpected argument 'bogus', try 'aix help group-demo leaf-a'{Environment.NewLine}",
            stderr);
        Assert.Contains("Usage: aix group-demo leaf-a [options]", stderr);
    }

    [Fact]
    public async Task 运行_help排版按显示宽度对齐()
    {
        // 总表:名字最长 start-demo(10 列)→ 全表列宽 12,恰满宽的名字也留得出两格空隙
        var (_, stdout, _) = await Run("help");
        Assert.Contains("  group-demo  分组 (subs: leaf-a, leaf-b, parented)", stdout);
        Assert.Contains("  no-default  无默认动作 (actions: Alpha, Beta)", stdout);
        Assert.Contains("  start-demo  演示命令 (actions: Boom, BoomLines, Kickoff)", stdout);
        Assert.Contains("  help        print this usage", stdout);
        // 右列为空的行不垫尾随空格;words-demo 命令没写 Desc,根清单拿 sole 动作的 Desc 顶上
        var lines = stdout.Split(Environment.NewLine);
        Assert.Contains("  words-demo  回声", lines);
        Assert.Contains("  bare", lines);

        // 子命令 leaf-c 和显式动作 Alpha 共用列宽，较短的 Beta 多垫一格。
        var (_, page, _) = await Run("help", "gate-demo");
        var rows = page.Split(Environment.NewLine);
        Assert.Contains("  leaf-c  叶子丙", rows);
        Assert.Contains("  Alpha   动作甲", rows);
        Assert.Contains("  Beta    动作乙", rows);

        // 选项节:列宽 = 最宽 --选项名 + 两格(--name 6 列/--words 7 列 → 列宽 9);
        // 数组行带 [] 与 repeatable:值 = 重复键
        var (_, words, _) = await Run("help", "words-demo");
        Assert.Contains("  --name   名字 (string, required)", words);
        Assert.Contains("  --words  剩余词 (string[], optional, repeatable)", words);
    }

    // ---------- 大小写:命令/子命令/help 词与选项、动作全库一个口径 ----------

    [Fact]
    public async Task 运行_命令与子命令大小写不敏感()
    {
        var (exitCode, stdout, stderr) = await Run("GROUP-DEMO", "LEAF-A");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("leaf-a run", stdout);

        // help 命令词与路径段同规
        var (code2, out2, _) = await Run("HELP", "GROUP-DEMO", "LEAF-A");
        Assert.Equal(0, code2);
        Assert.Contains("Usage: aix group-demo leaf-a", out2);
    }

    [Fact]
    public async Task 运行_enum_long_double参数绑定()
    {
        var (exitCode, stdout, stderr) = await Run("types-demo", "--mode=debug", "--count=9", "--ratio=1.5");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("mode=Debug count=9 ratio=1.5", stdout);

        // 全默认值:枚举默认值按名字绑定
        var (code2, out2, err2) = await Run("types-demo");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("mode=Release count=2 ratio=0.5", out2);

        // 枚举敲错报合法值;long/double 转不动报用法错
        var (code3, _, err3) = await Run("types-demo", "--mode=fast");
        Assert.Equal(2, code3);
        Assert.Contains("invalid value 'fast' for option --mode (expected: Debug|Release)", err3);

        var (code4, _, err4) = await Run("types-demo", "--count=abc");
        Assert.Equal(2, code4);
        Assert.Contains("invalid value 'abc' for option --count", err4);

        var (code5, _, err5) = await Run("types-demo", "--ratio=x");
        Assert.Equal(2, code5);
        Assert.Contains("invalid value 'x' for option --ratio", err5);

        // 数字值超出枚举底子类型范围 = 也是敲错值,按用法错报合法值(不是运行错)
        var (code6, _, err6) = await Run("types-demo", "--mode=99999999999999999999");
        Assert.Equal(2, code6);
        Assert.Contains("(expected: Debug|Release)", err6);

        // 在范围内的数字与逗号组合:Enum.Parse 认它们,命令行不认——只按名字绑
        var (code7, _, err7) = await Run("types-demo", "--mode=99");
        Assert.Equal(2, code7);
        Assert.Contains("invalid value '99' for option --mode", err7);

        var (code8, _, err8) = await Run("types-demo", "--mode=Debug,Release");
        Assert.Equal(2, code8);
        Assert.Contains("invalid value 'Debug,Release' for option --mode", err8);
    }

    [Fact]
    public async Task 运行_int数组按重复键逐个转换()
    {
        var (exitCode, stdout, stderr) = await Run("types-demo", "--ids=1", "--ids=2", "--ids=3");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("ids=1,2,3", stdout);

        // 元素转不动 = 用法错(与标量同一套规则);不给 = 空数组
        var (code2, _, err2) = await Run("types-demo", "--ids=x");
        Assert.Equal(2, code2);
        Assert.Contains("invalid value 'x' for option --ids", err2);

        var (code3, out3, err3) = await Run("types-demo");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("ids=", out3);
    }

    [Fact]
    public async Task 运行_help页枚举选项列出合法值()
    {
        var (_, stdout, _) = await Run("help", "types-demo");
        Assert.Contains("--mode", stdout);
        Assert.Contains("(Debug|Release, default: Release)", stdout);
        Assert.Contains("(long, default: 2)", stdout);
        Assert.Contains("(double, default: 0.5)", stdout);
    }

    // ---------- 热侧装载:业务命令 dll 按需装进可卸载 ALC,不再钉进 Default ----------

    private static HashSet<long> ContextIds() => ContextRegistry.List().Select(c => c.Id).ToHashSet();

    // 命令返回后环境可能已经回收。查登记历史而不是当前仍在使用该程序集的环境。
    private static ContextInfo ExecutedContext(HashSet<long> before, string name)
    {
        var context = Assert.Single(ContextRegistry.List(), c => !before.Contains(c.Id));
        Assert.Contains(context.Assemblies, a => a.Name == name && a.SourceId == context.Id);
        Assert.True(context.State is ContextState.Unloading or ContextState.Unloaded);
        return context;
    }

    private static void AssertNoNewContext(HashSet<long> before) =>
        Assert.DoesNotContain(ContextRegistry.List(), c => c.Kind != ContextKind.Default && !before.Contains(c.Id));

    [Fact]
    public async Task 运行_业务命令dll按需装载不进Default_异步动作结束释放临时环境()
    {
        var before = ContextIds();
        var (exitCode, stdout, stderr) = await RunHot("hot-demo");
        Assert.Empty(stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal($"hot run{Environment.NewLine}", stdout);

        var context = ExecutedContext(before, "SampleHot");
        Assert.Equal(ContextKind.Temporary, context.Kind);
        Assert.Equal("hot-demo", context.Owner);
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
    }

    [Fact]
    public async Task 运行_选不到业务动作不创建环境()
    {
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "missing");
        Assert.Equal(Command.Invalid, code);
        Assert.Contains("unknown action 'missing'", error);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 运行_业务动作抛异常也释放临时环境()
    {
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "inspect", "--names=missing");
        Assert.Equal(Command.Invalid, code);
        Assert.Contains("unknown command 'missing'", error);
        var context = ExecutedContext(before, "SampleHot");
        Assert.Equal(ContextKind.Temporary, context.Kind);
    }

    [Fact]
    public async Task 运行_未登记的命令程序集不创建环境()
    {
        var before = ContextIds();
        var cmd = new CommandInfo("missing", "Missing.Command", "", [new ActionInfo("Run", "", []) { Default = true }])
            { AsmName = "Missing.Command" };
        var ctx = new CommandContext([cmd.Name], new Dictionary<string, CommandInfo> { [cmd.Name] = cmd });
        var error = await Assert.ThrowsAsync<Exception>(() => Aix.Execute(ctx));
        Assert.Contains("assembly 'Missing.Command' is not registered", error.Message);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 运行_外部命令通过Context读取内置命令与业务命令树()
    {
        var dir = HotDeployDir();
        try
        {
            var (exitCode, stdout, stderr) = await RunIn(dir, "HOT-DEMO", "inspect",
                "--names=HELP", "--names=VeRsIoN", "--names=HOT-DEMO", "--names=SVC-DEMO");
            Assert.Empty(stderr);
            Assert.Equal(Command.Ok, exitCode);
            Assert.Equal(new[]
            {
                "help: help (aix/Aix.Cli.Builtin.Help)",
                "  ShowUsage()", // 原样尾参不登记为绑定选项。
                "version: version (aix/Aix.Cli.Builtin.Version)",
                "  Print()",
                "hot-demo: hot-demo (SampleHot/SampleHot.Hot)",
                "  Inspect(names: string[])",
                "  Launch(fail: bool)",
                "  Run()",
                "svc-demo: svc-demo (Aix.Cli.Tests/Aix.Cli.Tests.Fixtures+Svc)",
                "svc-demo start: start (Aix.Cli.Tests/Aix.Cli.Tests.Fixtures+Svc+Middle+Start)",
                "  Run(port: int)"
            }, stdout.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_help零装载()
    {
        // 按需装载: help 只读元数据(扫描登记名册 + MLC 发现命令), 业务 dll 一个都不真装。
        var before = ContextIds();
        var dir = HotDeployDir();
        try
        {
            var (exitCode, stdout, _) = await RunIn(dir, "help");
            Assert.Equal(0, exitCode);

            // 前提: 业务 dll 确实扫描登记了、命令也发现了, 下面的"没装"才有意义
            Assert.NotNull(Metadata.Get("SampleHot"));
            Assert.Contains("hot-demo", stdout);
            AssertNoNewContext(before);
            Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---------- 部署目录扫描:登记侧(Metadata.Scan)查出的问题一次报全, 有问题就不启动 ----------

    [Fact]
    public async Task 运行_部署目录里有坏文件_问题一次报全不启动()
    {
        // 部署目录里躺着连合法 PE 都不是的文件(拷一半/文本改名): 是部署坏了, 不是"跳过它接着启动"。
        // 查出的问题一次报全(一个问题一行), 有问题就不启动: version 也不执行, 按运行错退 1
        var dir = Path.Combine(Path.GetTempPath(), "aix-baddll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "bad.dll"), "not a managed dll");
            File.WriteAllText(Path.Combine(dir, "worse.dll"), "not a managed dll either");
            File.Copy(HotDll, Path.Combine(dir, "SampleHot.dll"), true);

            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);

            // 两份坏文件各占一行, 行里带文件名: 部署的人照着找
            var lines = stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Contains(lines, l => l.Contains("bad.dll"));
            Assert.Contains(lines, l => l.Contains("worse.dll"));
            // 问题清单每行自成一条问题的描述: 都带 aix: 前缀, 不带异常类型前缀(那是运行错的异常才带的)
            Assert.All(lines, l => Assert.StartsWith("aix: ", l));
            Assert.DoesNotContain(lines, l => l.Contains("Exception"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_部署目录业务dll里的违约命令_报问题不启动()
    {
        // 问题不只有登记侧(Metadata.Scan 的坏文件/多带一份)会查: 业务 dll 里的命令违反契约,
        // 命令发现(Discover)同样记进问题单子——一次报全(一个问题一行), 有问题就不启动: version 也不执行, 按运行错退 1
        var dir = Path.Combine(Path.GetTempPath(), "aix-brokencmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(BrokenSample.DllPath, Path.Combine(dir, "SampleBroken.dll"));

            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);

            // 一条问题一行: 带 aix: 前缀、不带异常类型名, 句子与命令发现那边(Resolve 抛的)同一句
            var lines = stderr.Split(Environment.NewLine);
            Assert.Equal("", lines[^1]); // 最后一条也以换行结尾
            Assert.Equal(BrokenSample.Contracts.Values.Select(p => $"aix: {p}").Order(StringComparer.Ordinal),
                lines[..^1].Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_部署目录里只查出一个问题_报错一行不带类型名()
    {
        // 这条坏文件是 Aix.Alc 的 Metadata.Scan 查出的(命令发现自己查出的问题抛的是同一个类型)。
        // 问题清单只有一条时也是一条问题描述: 带 aix: 前缀、不带异常类型名,不因为只有一行就变了样
        var dir = Path.Combine(Path.GetTempPath(), "aix-onedll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "bad.dll"), "not a managed dll");

            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);
            var line = Assert.Single(stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal($"aix: invalid assembly '{Path.Combine(dir, "bad.dll")}' (bad dll format)", line);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_部署目录子目录里的dll递归找到()
    {
        // 部署目录按 libs/apps 分子目录放 dll: 扫描登记(Metadata.Scan)递归列文件, 不是只看根这一层。
        // 用外来的 SampleHot: exe 旁已有的 dll 拷过去会被当成部署里另带的一份, 扫描直接报错
        var dir = Path.Combine(Path.GetTempPath(), "aix-sub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        try
        {
            File.Copy(HotDll, Path.Combine(dir, "apps", "SampleHot.dll"), true);
            var (exitCode, stdout, stderr) = await RunIn(dir, "help");
            Assert.Equal(0, exitCode);
            Assert.Empty(stderr);
            Assert.Contains("hot-demo", stdout);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_部署目录里另带一份内容相同的aixdll_报错不启动()
    {
        // 部署时 libs 里多躺了一份 aix.dll(构建输出拷引用), exe 旁还有一份: aix 自己的程序集运行时只用 exe 旁那个,
        // 部署里另带的一份不管内容是否相同都是部署错误: 扫描报错带上这份的路径, aix 不启动, 按运行错退 1
        var dir = Path.Combine(Path.GetTempPath(), "aix-dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "libs"));
        try
        {
            var copy = Path.Combine(dir, "libs", "aix.dll");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "aix.dll"), copy);

            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);
            Assert.Contains(copy, stderr);
            Assert.Contains("provided by aix or .NET itself", stderr);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_只扫描工作目录和exe旁目录_忽略BASEDIR()
    {
        var root = Directory.CreateTempSubdirectory("aix-scan-");
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        try
        {
            var cwd = root.CreateSubdirectory("work");
            var server = root.CreateSubdirectory("server");
            File.WriteAllText(Path.Combine(server.FullName, "bad.dll"), "not a managed dll");
            Environment.SetEnvironmentVariable("BASEDIR", server.FullName);

            File.Copy(HotDll, Path.Combine(cwd.FullName, "SampleHot.dll"));
            var (exitCode, stdout, stderr) = await RunIn(cwd.FullName, "help");
            Assert.Equal(0, exitCode);
            Assert.Empty(stderr);
            Assert.Contains("hot-demo", stdout);
            Assert.Contains("start-demo", stdout);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            root.Delete(true);
        }
    }

    [Fact]
    public void aix自己dll里的命令_都关了扩展()
    {
        // 入口先登记内置命令，留下的命令树不含外部子命令，所以这些命令不能接受别的程序集挂靠。
        var builtins = typeof(Aix).Assembly.GetTypes()
            .Where(t => t.IsDefined(typeof(CommandAttribute), false))
            .ToList();

        // 前提: help/version 确实都是 [Command], 下面的"都关了"才有意义
        Assert.Contains(builtins, t => t.Name == "Help");
        Assert.Contains(builtins, t => t.Name == "Version");
        Assert.All(builtins, t => Assert.False(t.GetCustomAttribute<CommandAttribute>()?.Extensible ?? true,
            $"{t.FullName} must set Extensible = false"));
    }

    [Fact]
    public async Task 运行_业务目录另带一份aix自己的程序集_报错不启动()
    {
        // 名字属于 aix 自己的程序集(Aix.Utils, 在测试进程的 TPA 清单里), 业务目录里另带了一份:
        // 部署错误, aix 不启动(version 也不执行), 报错带上这份的路径和版本, 按运行错退 1
        var dir = Path.Combine(Path.GetTempPath(), "aix-provided-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        // 现造一份同名的: 程序集名 Aix.Utils, 版本 9.9.9.9, 里面是空的
        var copy = Path.Combine(dir, "Aix.Utils.dll");
        var fake = new PersistedAssemblyBuilder(new AssemblyName("Aix.Utils") { Version = new Version(9, 9, 9, 9) },
            typeof(object).Assembly);
        fake.DefineDynamicModule("Aix.Utils");
        fake.Save(copy);
        try
        {
            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);
            Assert.Contains(copy, stderr);
            Assert.Contains("Aix.Utils 9.9.9.9", stderr);
            Assert.Contains("provided by aix or .NET itself", stderr);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
