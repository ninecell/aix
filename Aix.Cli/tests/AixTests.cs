using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

// 这些测试会修改工作目录、环境变量和控制台输出流，必须串行运行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Cli.Tests;

// 从程序入口运行命令，验证命令选择、参数绑定、帮助文本、错误输出和退出码。
public partial class AixTests
{
    // 匹配版本号开头的主版本、次版本和修订号。
    // 说明：没有版本标签时，MinVer 也可能生成 0.0.0-aix.0 这样的预发布版本。
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    // 获取不在测试进程依赖清单中的 SampleHot 程序集路径。
    private static string HotDll => SampleFiles.Dll("SampleHot");

    // 创建仅包含 SampleHot.dll 的临时部署目录并返回其路径。
    // 注意：使用后需删除该目录。样例输出目录还包含 Aix.Cmd.dll，直接扫描会因重复部署已有依赖而失败。
    private static string HotDeployDir()
    {
        var hot = HotDll;
        Assert.True(File.Exists(hot), $"sample dll not found: {hot}, build the solution first");
        var dir = Path.Combine(Path.GetTempPath(), "aix-hot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(hot, Path.Combine(dir, "SampleHot.dll"));
        return dir;
    }

    // 在测试输出目录中执行命令，返回退出码和两种输出。
    // 说明：固定工作目录，避免测试运行器从仓库根目录启动时递归扫描整个仓库。
    private static Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args)
    {
        return RunIn(AppContext.BaseDirectory, args);
    }

    // 在测试进程中运行单个测试，或直接调用命令行入口。显式用 UTF-8 写入管道，不改 Windows 控制台代码页。
    private static async Task<int> Main(string[] args)
    {
        if (args is not ["cli", .. var command]) return await TestProcess.Main(args);
        await using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        await using var stderr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        Console.SetOut(stdout);
        Console.SetError(stderr);
        return await Aix.Main(command);
    }

    // 以测试程序集为入口，保证测试命令和依赖仍由默认环境加载。
    internal static Task<(int ExitCode, string Stdout, string Stderr)> Launch(string dir, string[] args,
        Action<System.Diagnostics.ProcessStartInfo>? configure = null) =>
        TestProcess.Run(dir, [typeof(AixTests).Assembly.Location, "cli", .. args], configure);

    // 需要观察装载记录或静态回调时，整个测试已在独立进程中，直接执行入口。
    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunIn(string dir, params string[] args)
    {
        if (!TestProcess.IsChild) return await Launch(dir, args);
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
        // 预发布标识属于版本号，只有加号及其后的构建元数据应被省略。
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
        Assert.Equal($"aix: unknown command 'bogus', try 'aix help'{Environment.NewLine}", stderr);
    }

    [Fact]
    public async Task 运行_命令清单按名字排序()
    {
        var (_, stdout, _) = await Run();
        // 命令名不含空白，因此按第一个空格截取即可，不必依赖随内容变化的列宽。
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
        if (await TestProcess.Fork(this)) return;
        // 测试命令已在默认加载上下文中，不应再加载一份测试程序集。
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
        // 省略选项与只写 --debug 含义不同：前者保留默认值，后者表示 true。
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
        // 同步和异步动作都能自行指定非零退出码，不能统一改成 1。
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
        // 这里的开关默认开启，未声明默认值的数组则应为空。
        var (exitCode, stdout, stderr) = await Run("shape-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("flag=True ratio=0.5 colors=", stdout);

        // 浮点数的解析不应受系统区域设置影响；重复指定的枚举值须按原顺序绑定。
        var (code2, out2, err2) =
            await Run("shape-demo", "--flag=false", "--ratio=0.25", "--colors=red", "--colors=BLUE");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("flag=False ratio=0.25 colors=Red,Blue", out2);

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
        // 数组显式声明默认值为 null 时，省略该选项不应得到空数组。
        var (exitCode, stdout, stderr) = await Run("null-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("null note=<null> ids=<null>", stdout);

        var (_, page, _) = await Run("help", "null-demo");
        // 没有说明文字时，类型前的空格仍然保留。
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
        // 多动作命令需要在错误中标明缺少选项的是哪个动作。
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

        // 默认动作不需要输入方法名，报错也只应显示命令路径。
        var (code2, out2, err2) = await Run("start-demo", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.StartsWith(
            $"aix: unknown option --nope for 'start-demo', try 'aix help start-demo'{Environment.NewLine}", err2);

        // --help 不是保留选项，命令未声明它时应按未知选项处理。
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
        // 未开启调试时，错误信息不应包含调用堆栈。
        Assert.Contains("aix: InvalidOperationException: boom", stderr);
        Assert.DoesNotContain("   at ", stderr);
    }

    [Fact]
    public async Task 运行_动作异常的消息有多行_第一行仍带异常类型()
    {
        // 只有汇总的问题清单省略类型名，不能根据消息是否换行判断异常类型。
        var (exitCode, stdout, stderr) = await Run("start-demo", "boomlines");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        Assert.Equal(
            ["aix: InvalidOperationException: boom line 1", "aix: boom line 2"],
            stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task 运行_异常消息带Windows行尾_输出不带多余的回车()
    {
        // 按 \n 分行后须去掉原有的 \r，否则写入系统换行符时会多出一个回车。
        var (exitCode, stdout, stderr) = await Run("crlf-boom");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        Assert.Equal(
            ["aix: InvalidOperationException: line1", "aix: line2"],
            stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.DoesNotContain("\r\r", stderr);
    }

    [Fact]
    public async Task 运行_实参是派生上下文也只调用契约规定的构造函数()
    {
        if (await TestProcess.Fork(this)) return;
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]);
        ProcessAssemblies.Register(assemblies);
        using var tree = Commands.Scan(assemblies);
        var ctx = new Fixtures.DerivedCommandContext(["ctor-boom", "Run"]);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => tree.Execute(ctx));
        Assert.Equal("ctor boom", e.Message);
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
        // 反射调用构造函数会包装异常，报告中应显示原始异常的类型和消息。
        var (exitCode, stdout, stderr) = await Run("ctor-boom", "Run");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("aix: InvalidOperationException: ctor boom", stderr);
        Assert.DoesNotContain("TargetInvocationException", stderr);
    }

    [Fact]
    public async Task 运行_AIX_DEBUG时动作异常带堆栈()
    {
        var (exitCode, _, stderr) = await Launch(AppContext.BaseDirectory, ["start-demo", "boom"],
            start => start.Environment["AIX_DEBUG"] = "1");
        Assert.Equal((int)Command.Error, exitCode);
        Assert.Contains("boom", stderr);
        Assert.Contains("   at ", stderr);
    }

    [Fact]
    public async Task 运行_缺动作词报错并附该命令用法()
    {
        var (exitCode, stdout, stderr) = await Run("no-default");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("command 'no-default' requires an action", stderr);
        Assert.Contains("try 'aix help no-default'", stderr);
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
        Assert.Contains("--node", stdout);
        Assert.Contains("节点名", stdout);
        Assert.Contains("(string, default: game)", stdout);
        Assert.Contains("(int, default: 3600)", stdout);
        Assert.Contains("(bool, default: false)", stdout);
        Assert.Contains("(int, required)", stdout); // Kickoff 的 userid 没有默认值。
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
        // 输出用逗号连接数组元素，可据此检查重复选项的顺序。
        var (exitCode, stdout, stderr) = await Run("words-demo", "--name=n", "--words=a", "--words=b");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("echo name=n words=a,b", stdout);

        // 省略数组选项不算缺少必填参数。
        var (code2, out2, err2) = await Run("words-demo", "--name=n");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("echo name=n words=", out2);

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
    [InlineData("group-demo", "leaf-b", "Run")] // 仅有默认 Raw 动作时，方法名本身也应作为输入保留。
    [InlineData("exit-demo", "Forward", "Five")] // 选定 Raw 动作后，同级动作名也是普通参数。
    [InlineData("deep-demo", "Forward", "mid-demo")] // 同级子命令名也不应改变已选定的动作。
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
        // 普通动作不接收位置参数，即使方法参数是数组也不例外。
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff", "junk");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unexpected argument 'junk'", stderr);

        var (code2, _, err2) = await Run("words-demo", "--name=n", "a");
        Assert.Equal(2, code2);
        Assert.Contains("unexpected argument 'a'", err2);
    }

    [Fact]
    public async Task 运行_标量选项重复给值报用法错()
    {
        // 标量选项不能重复指定，不能用最后一次输入覆盖前值。
        var (exitCode, _, stderr) = await Run("start-demo", "--node=a", "--node=b");
        Assert.Equal(2, exitCode);
        Assert.Contains("option --node given multiple times", stderr);
    }

    [Fact]
    public async Task 运行_help路径词与commands选项同一条通道()
    {
        // 命令路径可以直接写出，也可以按顺序用 --commands=name 指定各段。
        var (exitCode, stdout, stderr) = await Run("help", "--commands=words-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix words-demo [options]", stdout);
        // 命令本身没有说明时，使用唯一默认动作的说明。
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
        // help 只接受 --commands，不应把 --command 或 --path 当作别名。
        var (exitCode, _, stderr) = await Run("help", "--command=start-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        // 错误中的帮助路径应指向 help 本身。
        Assert.Contains("aix: unknown option --command for 'help', try 'aix help help'", stderr);

        var (code2, _, err2) = await Run("help", "--path=start-demo");
        Assert.Equal(2, code2);
        Assert.Contains("unknown option --path", err2);
    }

    [Fact]
    public async Task 运行_help路径末段是动作给动作用法页()
    {
        var (exitCode, stdout, stderr) = await Run("help", "start-demo", "kickoff");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix start-demo Kickoff [options]", stdout);
        Assert.Contains("踢人下线", stdout);
        Assert.Contains("--userid", stdout);
        // 单个动作的选项无需再按动作名分组。
        Assert.DoesNotContain("Options for", stdout);

        // 查找时忽略大小写，显示时仍应使用声明中的拼写。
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
        // 动作只能位于路径末尾。中间段无效时应报告完整输入，而非推测要显示哪条命令的帮助。
        var (exitCode, stdout, stderr) = await Run("help", "group-demo", "bogus", "x");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Equal($"aix: unknown command or action 'group-demo bogus x', try 'aix help'{Environment.NewLine}",
            stderr);
    }

    [Fact]
    public async Task 运行_单默认动作命令的页不教敲动作词()
    {
        // 默认动作不需要输入方法名，用法页也不应提示输入动作名。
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

    // 验证嵌套声明和 Parent 指定的子命令在执行、帮助和报错中使用相同的路径。

    [Fact]
    public async Task 运行_子命令下钻执行与Parent挂靠()
    {
        var (exitCode, stdout, stderr) = await Run("group-demo", "leaf-a");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("leaf-a run", stdout);

        // 通过 Parent 指定父命令后，该命令不再是根命令。
        var (code2, out2, err2) = await Run("group-demo", "parented", "Run");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("parented run", out2);
    }

    [Fact]
    public async Task 运行_容器自己的动作与子命令并存各自可达()
    {
        // 省略子命令名时应执行父命令的默认动作。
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
        // 没有默认动作时，提示应同时说明可以指定子命令或动作，并列出两者。
        var (exitCode, stdout, stderr) = await Run("gate-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: command 'gate-demo' requires a sub command or an action, try 'aix help gate-demo'{Environment.NewLine}",
            stderr);
        Assert.Contains("Sub Commands:", stderr);
        Assert.Contains("Actions:", stderr);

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
        // 无法判断输入指的是子命令还是动作，错误信息应同时说明这两种可能。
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
        // 缺少子命令选项时，错误信息和帮助提示都应定位到完整的子命令路径。
        var (exitCode, stdout, stderr) = await Run("svc-demo", "start");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains(
            $"aix: missing required option --port for 'svc-demo start', try 'aix help svc-demo start'{Environment.NewLine}",
            stderr);

        // 先检查必填选项，再报告未知选项。补齐必填项才能单独验证未知选项错误。
        var (code2, out2, err2) = await Run("svc-demo", "start", "--port=80", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("aix: unknown option --nope for 'svc-demo start', try 'aix help svc-demo start'", err2);

        var (code3, out3, err3) = await Run("svc-demo", "start", "--port=80");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("svc start port=80", out3);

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
        var (exitCode, stdout, stderr) = await Run("deep-demo", "mid-demo", "leaf-d");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("deep run", stdout);

        var (code2, page, err2) = await Run("help", "deep-demo", "mid-demo", "leaf-d");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("Usage: aix deep-demo mid-demo leaf-d [options]", page);

        // 路径在中间一级匹配失败时，错误应指向最近匹配的父命令。
        var (code3, _, err3) = await Run("deep-demo", "mid-demo", "bogus");
        Assert.Equal(2, code3);
        Assert.Contains("unknown sub command 'bogus' for command 'deep-demo mid-demo'", err3);
    }

    [Fact]
    public async Task 运行_单个非默认动作的命令_动作词必敲()
    {
        // 动作是否可以省略由默认标记决定，与动作数量无关。
        var (exitCode, stdout, stderr) = await Run("solo-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith(
            $"aix: command 'solo-demo' requires an action, try 'aix help solo-demo'{Environment.NewLine}", stderr);
        Assert.Contains("Usage: aix solo-demo <action> [options]", stderr);
        Assert.Contains("Actions:", stderr);
        // 只有一组选项时，标题无需再标明动作名。
        Assert.Contains("Options:", stderr);
        Assert.DoesNotContain("Options for", stderr);

        var (code2, out2, err2) = await Run("solo-demo", "run");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("aix: missing required option --x for 'solo-demo', try 'aix help solo-demo'", err2);

        var (code3, out3, err3) = await Run("solo-demo", "run", "--x=3");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("solo x=3", out3);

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

        // 没有动作的分组只应列出子命令。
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
        // 最长的根命令名占十列，说明文字前仍需保留两列间距。
        var (_, stdout, _) = await Run("help");
        Assert.Contains("  group-demo  分组 (subs: leaf-a, leaf-b, parented)", stdout);
        Assert.Contains("  no-default  无默认动作 (actions: Alpha, Beta)", stdout);
        Assert.Contains("  start-demo  演示命令 (actions: Boom, BoomLines, Kickoff)", stdout);
        Assert.Contains("  help        print this usage", stdout);
        // 没有说明时行末不补空格；words-demo 则使用唯一默认动作的说明。
        var lines = stdout.Split(Environment.NewLine);
        Assert.Contains("  words-demo  回声", lines);
        Assert.Contains("  bare", lines);

        // 子命令和动作共用列宽。leaf-c、Alpha 和 Beta 的显示宽度依次相差一列。
        var (_, page, _) = await Run("help", "gate-demo");
        var rows = page.Split(Environment.NewLine);
        Assert.Contains("  leaf-c  叶子丙", rows);
        Assert.Contains("  Alpha   动作甲", rows);
        Assert.Contains("  Beta    动作乙", rows);

        // --words 占七列，列间再留两格，因此两行说明都从相同位置开始。
        var (_, words, _) = await Run("help", "words-demo");
        Assert.Contains("  --name   名字 (string, required)", words);
        Assert.Contains("  --words  剩余词 (string[], optional, repeatable)", words);
    }

    // 验证命令、动作、帮助路径、选项名和枚举名称均不区分大小写。

    [Fact]
    public async Task 运行_命令与子命令大小写不敏感()
    {
        var (exitCode, stdout, stderr) = await Run("GROUP-DEMO", "LEAF-A");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("leaf-a run", stdout);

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

        var (code2, out2, err2) = await Run("types-demo");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("mode=Release count=2 ratio=0.5", out2);

        var (code3, _, err3) = await Run("types-demo", "--mode=fast");
        Assert.Equal(2, code3);
        Assert.Contains("invalid value 'fast' for option --mode (expected: Debug|Release)", err3);

        var (code4, _, err4) = await Run("types-demo", "--count=abc");
        Assert.Equal(2, code4);
        Assert.Contains("invalid value 'abc' for option --count", err4);

        var (code5, _, err5) = await Run("types-demo", "--ratio=x");
        Assert.Equal(2, code5);
        Assert.Contains("invalid value 'x' for option --ratio", err5);

        // 即使数字超过枚举基础类型的范围，也应报告可选名称，而不是数值溢出异常。
        var (code6, _, err6) = await Run("types-demo", "--mode=99999999999999999999");
        Assert.Equal(2, code6);
        Assert.Contains("(expected: Debug|Release)", err6);

        // Enum.Parse 支持数字和逗号分隔的组合，但命令行只接受单个名称。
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

        // 数组元素的转换规则与标量相同，省略整个选项则得到空数组。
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

    // 验证外部命令按需加载，且执行结束后不再占用临时加载上下文。

    // 记录调用前已登记的加载上下文编号，以便识别本次调用新建的上下文。
    private static HashSet<long> ContextIds() => ContextRegistry.List().Select(c => c.Id).ToHashSet();

    // 查找本次调用为指定程序集创建的唯一加载上下文，并确认已经开始卸载。
    // 说明：命令返回时上下文可能已经回收，因此要查询登记历史。
    private static ContextInfo ExecutedContext(HashSet<long> before, string name)
    {
        var context = Assert.Single(ContextRegistry.List(), c => !before.Contains(c.Id));
        Assert.Contains(context.Assemblies, a => a.Name == name && a.SourceId == context.Id);
        Assert.True(context.State is ContextState.Unloading or ContextState.Unloaded);
        return context;
    }

    // 确认调用期间没有新建非默认加载上下文。
    private static void AssertNoNewContext(HashSet<long> before) =>
        Assert.DoesNotContain(ContextRegistry.List(), c => c.Id != ContextRegistry.DefaultId && !before.Contains(c.Id));

    [Fact]
    public async Task 运行_业务命令dll按需装载不进Default_异步动作结束释放临时环境()
    {
        if (await TestProcess.Fork(this)) return;
        var before = ContextIds();
        var (exitCode, stdout, stderr) = await RunHot("hot-demo");
        Assert.Empty(stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal($"hot run{Environment.NewLine}", stdout);

        var context = ExecutedContext(before, "SampleHot");
        Assert.True(context.IsCollectible);
        Assert.Equal("hot-demo", context.Name);
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
    }

    [Fact]
    public async Task 运行_选不到业务动作不创建环境()
    {
        if (await TestProcess.Fork(this)) return;
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "missing");
        Assert.Equal(Command.Invalid, code);
        Assert.Contains("unknown action 'missing'", error);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 运行_业务动作抛异常也释放临时环境()
    {
        if (await TestProcess.Fork(this)) return;
        var before = ContextIds();
        var (code, _, error) = await RunHot("hot-demo", "inspect", "--names=missing");
        Assert.Equal(Command.Invalid, code);
        Assert.Contains("unknown command 'missing'", error);
        var context = ExecutedContext(before, "SampleHot");
        Assert.True(context.IsCollectible);
    }

    [Fact]
    public async Task 运行_未登记的命令程序集不创建环境()
    {
        if (await TestProcess.Fork(this)) return;
        var before = ContextIds();
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]).Update([HotDll]);
        ProcessAssemblies.Register(assemblies);
        using var tree = Commands.Scan(assemblies);
        Assert.True(ProcessAssemblies.Active.Prepare([], ["SampleHot"]).TryPublish());
        var error = await Assert.ThrowsAsync<Exception>(() => tree.Execute(new CommandContext(["hot-demo"])));
        Assert.Contains("assembly 'SampleHot' is not registered", error.Message);
        AssertNoNewContext(before);
    }

    [Fact]
    public async Task 运行_外部命令读取进程中的内置命令与业务命令树()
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
                "  ShowUsage()", // Raw 动作接收原始参数，不登记绑定选项。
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
        if (await TestProcess.Fork(this)) return;
        // 帮助页只需读取元数据，不应为显示外部命令而加载其程序集执行代码。
        var before = ContextIds();
        var dir = HotDeployDir();
        try
        {
            var (exitCode, stdout, _) = await RunIn(dir, "help");
            Assert.Equal(0, exitCode);

            // 先确认扫描确实找到了样例命令，避免因未发现命令而误判为按需加载。
            Assert.Contains("hot-demo", stdout);
            AssertNoNewContext(before);
            Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // 验证部署目录扫描失败时逐项报告错误，并阻止命令执行。

    [Fact]
    public async Task 运行_部署目录里有坏文件_问题一次报全不启动()
    {
        if (await TestProcess.Fork(this)) return;
        // 即使请求的是内置 version 命令，遇到无效程序集文件也应终止启动并返回 1。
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

            // 两个损坏文件应各占一行，并能从提示中定位文件。
            var lines = stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Contains(lines, l => l.Contains("bad.dll"));
            Assert.Contains(lines, l => l.Contains("worse.dll"));
            // 扫描问题逐行带有程序名前缀，不附加异常类型名。
            Assert.All(lines, l => Assert.StartsWith("aix: ", l));
            Assert.DoesNotContain(lines, l => l.Contains("Exception"));
            Assert.Contains("not initialized", Assert.ThrowsAny<Exception>(() => Assemblies.Current).Message);
            Assert.Equal(Command.Ok, (await Run("version")).ExitCode);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_部署目录业务dll里的违约命令_报问题不启动()
    {
        // 即使只想执行内置的 version，发现非法命令也要停止本次启动。
        var dir = Path.Combine(Path.GetTempPath(), "aix-brokencmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(BrokenSample.DllPath, Path.Combine(dir, "SampleBroken.dll"));

            var (exitCode, stdout, stderr) = await RunIn(dir, "version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);

            // 命令声明错误应保留扫描时的原始消息，每条单独一行。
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
        // 文件扫描和命令检查使用相同的错误格式，即使只有一个问题也不显示异常类型名。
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
        // 使用独立样例验证子目录扫描。复制程序目录中已有的程序集会触发重复部署错误。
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
        // 即使文件内容完全相同，多部署一份 aix.dll 也应阻止启动，并在错误中指出副本路径。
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
        try
        {
            var cwd = root.CreateSubdirectory("work");
            var server = root.CreateSubdirectory("server");
            File.WriteAllText(Path.Combine(server.FullName, "bad.dll"), "not a managed dll");

            File.Copy(HotDll, Path.Combine(cwd.FullName, "SampleHot.dll"));
            var (exitCode, stdout, stderr) = await Launch(cwd.FullName, ["help"],
                start => start.Environment["BASEDIR"] = server.FullName);
            Assert.Equal(0, exitCode);
            Assert.Empty(stderr);
            Assert.Contains("hot-demo", stdout);
            Assert.Contains("start-demo", stdout);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void aix自己dll里的命令_都关了扩展()
    {
        // 命令默认允许跨程序集扩展，内置命令必须显式禁止其他程序集添加子命令。
        var builtins = typeof(Aix).Assembly.GetTypes()
            .Where(t => t.IsDefined(typeof(CommandAttribute), false))
            .ToList();

        // 先确认确实找到了内置命令，避免空集合使后续检查直接通过。
        Assert.Contains(builtins, t => t.Name == "Help");
        Assert.Contains(builtins, t => t.Name == "Version");
        Assert.All(builtins, t => Assert.False(t.GetCustomAttribute<CommandAttribute>()?.Extensible ?? true,
            $"{t.FullName} must set Extensible = false"));
    }

    [Fact]
    public async Task 运行_业务目录另带一份aix自己的程序集_报错不启动()
    {
        // 部署目录中的程序集与程序自带依赖同名时，应拒绝执行并报告副本路径和版本。
        var dir = Path.Combine(Path.GetTempPath(), "aix-provided-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        // 使用不同的版本号，以便确认错误信息指向部署目录中的副本。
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
