using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Aix.Alc;
using Aix.Cli;
using Aix.Cli.Core;
using Aix.Cli.Runtime;
using Xunit;

// 这些测试共享进程级的状态(Metadata 名册·Assemblies 现役表/BASEDIR·AIX_DEBUG 环境变量/控制台流),
// 没法隔离, 关掉 xunit 的并行, 串行跑(Alc 侧测试同一理由)
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Cli.Tests;

public class AixTests : IDisposable
{
    // MinVer 未打 tag 时也会给出 0.0.0-aix.0 这样的合法版本号
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

#if DEBUG
    private const string Config = "debug";
#else
    private const string Config = "release";
#endif

    // 热侧样例产物: SampleHot 不在测试进程的依赖清单里, 文件不归 Default 侧
    private static string HotDll =>
        Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleHot", Config, "SampleHot.dll");

    // 部署目录: 临时目录里只放业务 dll(SampleHot.dll), 用完调用方删掉。样例的产物目录不能直接当部署目录用:
    // 它还带着 aix.dll 等 aix 自己的程序集(构建输出拷引用), 扫描会按"部署里另带了一份"报错
    private static string HotDeployDir()
    {
        var hot = HotDll;
        Assert.True(File.Exists(hot), $"sample dll not found: {hot}, build the solution first");
        var dir = Path.Combine(Path.GetTempPath(), "aix-hot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(hot, Path.Combine(dir, "SampleHot.dll"));
        return dir;
    }

    // Aix.Run 每次都往进程级名册里登记、执行命令时往现役表里装: 每条测试结束清掉
    //(xunit 每条测试新建一个实例, 跑完调 Dispose), 不留给后面的测试
    public void Dispose()
    {
        Assemblies.Clear();
    }

    // 命令输出经 Logger 现取 Console.Out/Error 写终端:
    // 跑之前把控制台换成内存写入器,跑完换回来。测试里所有终端输出都发生在 Run 期间
    //(夹具动作也在 Run 里执行),不会漏出捕获窗口。
    // 扫描一个进程只许做一次(启动时): 每次跑之前清场, 相当于一次新的启动
    private static async Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args)
    {
        Assemblies.Clear();
        var (oldOut, oldErr) = (Console.Out, Console.Error);
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exitCode = await Aix.Run(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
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
        Assert.Contains("Usage: aix <command>", stdout);
    }

    [Fact]
    public async Task 运行_零词带help选项没人认领按用法错报()
    {
        // --help 不做保留选项(help 是命令):零词带着它没人认领,与命令后带它同一个出口
        var (exitCode, _, stderr) = await Run("--help");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Contains("unknown option --help", stderr);
    }

    [Fact]
    public async Task 运行_version命令打印SemVer版本号()
    {
        var (exitCode, stdout, stderr) = await Run("version");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Matches(SemVerStart, stdout.Trim());
    }

    [Fact]
    public async Task 运行_未知命令报错到stderr并以2退出()
    {
        var (exitCode, stdout, stderr) = await Run("bogus");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command 'bogus'", stderr);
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
        var (exitCode, stdout, stderr) = await Run("start-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("run node=game port=3600 debug=False", stdout);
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
    public async Task 运行_同名重载绑定带注解的方法()
    {
        // [Action] 只标在 Run(int x) 上:help 列 --x,执行也挑同一个方法绑——
        // 同名无参重载、静态同名方法都不是动作,不参与绑定
        //(修前:执行侧按名字拿第一个方法,绑到无参重载上,--x=5 报 unknown option)
        var (exitCode, stdout, stderr) = await Run("overload", "--x=5");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("run x=5", stdout);
    }

    [Fact]
    public async Task 运行_缺必填选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("missing required option --userid", stderr);
    }

    [Fact]
    public async Task 运行_未知动作与未知选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "bogus-action");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown action 'bogus-action'", stderr);

        var (code2, out2, err2) = await Run("start-demo", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("unknown option --nope", err2);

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
    public async Task 运行_构造函数抛异常报真实异常()
    {
        // 造实例也走反射,异常同样被裹进 TargetInvocationException:拆开还原,
        // 报业务自己的类型与消息,不是"Exception has been thrown by ..."一句废话
        var (exitCode, stdout, stderr) = await Run("ctor-boom");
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
        Assert.Contains("Usage: aix start-demo <action> [options]", stdout);
        Assert.Contains("演示命令", stdout);
        Assert.Contains("Kickoff", stdout);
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
        var (exitCode, stdout, stderr) = await Run("words-demo", "echo", "--name=n", "--words=a", "--words=b");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("echo name=n words=a,b", stdout);

        // 一个都不给 = 空数组,不是缺参(数组天然可选)
        var (code2, out2, err2) = await Run("words-demo", "echo", "--name=n");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("echo name=n words=", out2);

        // 单值也是数组:一个键一次
        var (code3, out3, err3) = await Run("words-demo", "echo", "--name=n", "--words=solo");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("echo name=n words=solo", out3);
    }

    [Fact]
    public async Task 运行_动作词之后的裸词一律报用法错()
    {
        // 命令行只有路径段与选项:数组也走重复键,动作词之后的裸词没有去处
        var (exitCode, stdout, stderr) = await Run("start-demo", "run", "junk");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unexpected argument 'junk'", stderr);

        // 带数组参数的命令也一样:裸词不进数组,值只在重复键里
        var (code2, _, err2) = await Run("words-demo", "echo", "--name=n", "a");
        Assert.Equal(2, code2);
        Assert.Contains("unexpected argument 'a'", err2);
    }

    [Fact]
    public async Task 运行_标量选项重复给值报用法错()
    {
        // 重复键是数组的形态:标量只吃一次,敲多次 = 敲多了,报出来(不静默取最后一个)
        var (exitCode, _, stderr) = await Run("start-demo", "run", "--node=a", "--node=b");
        Assert.Equal(2, exitCode);
        Assert.Contains("option --node given multiple times", stderr);
    }

    [Fact]
    public async Task 运行_help路径词与commands选项同一条通道()
    {
        // help 构造时把路径裸词转成重复的 --commands:直接敲 --commands 效果相同
        var (exitCode, stdout, stderr) = await Run("help", "--commands=words-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix words-demo [options]", stdout);
        // 命令没写 Desc:sole 页拿动作的 Desc(回声)顶上
        Assert.Contains("回声", stdout);

        // 混着来也行:手敲 --commands 在前、转成的路径词在后追加(help 特例,顺序是追加不是排序)
        var (code2, out2, _) = await Run("help", "--commands=group-demo", "leaf-a");
        Assert.Equal(0, code2);
        Assert.Contains("Usage: aix group-demo leaf-a", out2);
    }

    [Fact]
    public async Task 运行_help旧command与path选项已死()
    {
        // help 的路径词走 --commands:--command(更早的翻译通道)与 --path(上一版键名)都没人认领了
        var (exitCode, _, stderr) = await Run("help", "--command=start-demo");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Contains("unknown option --command", stderr);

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
        var (code2, out2, err2) = await Run("help", "GROUP-DEMO", "leaf-a", "RUN");
        Assert.Equal(0, code2);
        Assert.Empty(err2);
        Assert.Contains("Usage: aix group-demo leaf-a Run [options]", out2);
    }

    [Fact]
    public async Task 运行_help路径末段对不上子命令和动作报错()
    {
        var (exitCode, _, stderr) = await Run("help", "start-demo", "bogus");
        Assert.Equal(2, exitCode);
        Assert.Contains("unknown command or action 'start-demo bogus'", stderr);
    }

    [Fact]
    public async Task 运行_单默认动作命令的页不教敲动作词()
    {
        // 整条命令就是单个默认动作:动作词永远不用敲,页里不占位也不列动作(help 自己就长这样)
        var (exitCode, stdout, stderr) = await Run("help", "help");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix help [options]", stdout);
        Assert.Contains("print this usage", stdout);
        Assert.Contains("Options:", stdout);
        Assert.Contains("--commands", stdout);
        Assert.DoesNotContain("ShowUsage", stdout);

        // aix --help 的报错附的就是这页:同样不带 ShowUsage
        var (code2, _, err2) = await Run("--help");
        Assert.Equal((int)Command.Invalid, code2);
        Assert.Contains("unknown option --help", err2);
        Assert.Contains("Usage: aix help [options]", err2);
        Assert.DoesNotContain("ShowUsage", err2);

        // help 自己的动作词敲不出调用形态(aix help ShowUsage 跑不通):末段是它的
        // 动作词时退回整命令页,不印教人敲错的 Usage 行;拼错的词不享受退回,照常报未知
        var (code3, out3, err3) = await Run("help", "help", "ShowUsage");
        Assert.Equal(0, code3);
        Assert.Empty(err3);
        Assert.Contains("Usage: aix help [options]", out3);
        Assert.DoesNotContain("Usage: aix help ShowUsage", out3);

        var (code4, _, err4) = await Run("help", "help", "bogus");
        Assert.Equal((int)Command.Invalid, code4);
        Assert.Contains("unknown command or action 'help bogus'", err4);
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
        var (code2, out2, err2) = await Run("group-demo", "parented");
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
    public async Task 运行_help分组页子命令与动作两节并列()
    {
        var (exitCode, stdout, stderr) = await Run("help", "mixed-demo");
        Assert.Equal((int)Command.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix mixed-demo <sub command or action> [options]", stdout);
        Assert.Contains("Sub Commands:", stdout);
        Assert.Contains("inner", stdout);
        Assert.Contains("Actions:", stdout);
        Assert.Contains("容器自己的动作", stdout);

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
        Assert.Contains("Usage: aix group-demo leaf-a [options]", stdout);
    }

    [Fact]
    public async Task 运行_子命令的报错带完整路径()
    {
        var (exitCode, stdout, stderr) = await Run("group-demo", "leaf-a", "bogus");
        Assert.Equal((int)Command.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown action 'bogus' for command 'group-demo leaf-a'", stderr);
        Assert.Contains("try 'aix help group-demo leaf-a'", stderr);
    }

    [Fact]
    public async Task 运行_help排版按显示宽度对齐()
    {
        // 总表:名字最长 start-demo(10 列)→ 全表列宽 12,恰满宽的名字也留得出两格空隙
        var (_, stdout, _) = await Run("help");
        Assert.Contains("  group-demo  分组 (subs: leaf-a, leaf-b, parented)", stdout);
        Assert.Contains("  no-default  无默认动作 (actions: Alpha, Beta)", stdout);
        Assert.Contains("  help        print this usage", stdout);
        // 右列为空的行不垫尾随空格;words-demo 命令没写 Desc,根清单拿 sole 动作的 Desc 顶上
        var lines = stdout.Split(Environment.NewLine);
        Assert.Contains("  words-demo  回声", lines);
        Assert.Contains("  bare", lines);

        // 用法页:子命令与动作两节共用一列(inner 5 列/Run 3 列 → 列宽 7),描述起点上下对齐
        var (_, page, _) = await Run("help", "mixed-demo");
        Assert.Contains("  inner  内层", page);
        Assert.Contains("  Run    容器自己的动作", page);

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

    [Fact]
    public async Task 运行_业务命令dll按需装载不进Default()
    {
        // BASEDIR 指到只放了 SampleHot.dll 的部署目录(见 HotDeployDir): SampleHot 不在测试进程的依赖清单里,
        // 文件不归 Default 侧, 执行它时才装进自己的可卸载 ALC
        var dir = HotDeployDir();
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        Environment.SetEnvironmentVariable("BASEDIR", dir);
        try
        {
            // Run 先清场, 下面的"装上了"就是这次执行装的
            var (exitCode, stdout, stderr) = await Run("hot-demo");
            Assert.Equal(0, exitCode);
            Assert.Empty(stderr);
            Assert.Contains("hot run", stdout);
        }
        finally
        {
            // 还原成进测试前的值(没有就是 null = 删掉), 不吃掉外部设过的 BASEDIR
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            Directory.Delete(dir, true);
        }

        // 装进现役表(每 dll 一个可卸载 ALC);Default ALC 里没有它, 类型身份不分裂
        Assert.NotNull(Assemblies.Get("SampleHot"));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies,
            a => a.GetName().Name == "SampleHot");
    }

    [Fact]
    public async Task 运行_help零装载()
    {
        // 按需装载: help 只读元数据(扫描登记名册 + MLC 发现命令), 业务 dll 一个都不真装。
        // BASEDIR 指到只放了 SampleHot.dll 的部署目录(见 HotDeployDir), 让业务 dll 也进扫描范围
        var dir = HotDeployDir();
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        Environment.SetEnvironmentVariable("BASEDIR", dir);
        try
        {
            var (exitCode, stdout, _) = await Run("help");
            Assert.Equal(0, exitCode);

            // 前提: 业务 dll 确实扫描登记了、命令也发现了, 下面的"没装"才有意义
            Assert.NotNull(Metadata.GetMeta("SampleHot"));
            Assert.Contains("hot-demo", stdout);
            // 名册里登记的一个都没进现役表, 默认 ALC 里也没有
            Assert.All(Metadata.Metas().Keys, name => Assert.Null(Assemblies.Get(name)));
            Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
        }
        finally
        {
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task 运行_业务目录扫描失败降为一行警告内建命令照常()
    {
        // basedir 扫描出错不再整个报废:一行警告后 help/version(exe 旁目录已扫进)照常能用,
        // 业务命令从缺
        var dir = Path.Combine(Path.GetTempPath(), "aix-scanfail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "bad.dll"), "not a managed dll");
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        Environment.SetEnvironmentVariable("BASEDIR", dir);
        try
        {
            var (exitCode, stdout, stderr) = await Run("version");
            Assert.Equal(0, exitCode);
            Assert.Matches(SemVerStart, stdout.Trim());
            Assert.Contains("command scan failed", stderr);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            Directory.Delete(dir, true);
        }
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
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        Environment.SetEnvironmentVariable("BASEDIR", dir);
        try
        {
            var (exitCode, stdout, stderr) = await Run("version");
            Assert.Equal((int)Command.Error, exitCode);
            Assert.Empty(stdout);
            Assert.Contains(copy, stderr);
            Assert.Contains("Aix.Utils 9.9.9.9", stderr);
            Assert.Contains("provided by aix or .NET itself", stderr);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            Directory.Delete(dir, true);
        }
    }
}
