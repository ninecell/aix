using System.Reflection;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli;

// aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块，
// 按开头的裸词分发（命令名后可以逐级跟子命令名），help/version 也是其中两条普通命令。
// Run 负责准备和兜底：切词（纯词法，在 Context 里做）→ 自加载 aix.dll 里的命令 → 扫描登记 → 发现命令，
// 然后交给 Runner：逐词吃头下钻到命令/子命令 → 创建 → 挑动作 → 绑参数 → 执行，输出经 Command.WriteError 写到控制台；
// 过程中抛出的用法错、运行错都回到 Run 里，收口成一行错误和退出码。
internal static class Aix
{
    private const string BasedirEnv = "BASEDIR";
    private const string DebugEnv = "AIX_DEBUG";

    // 程序名:报错行的前缀、用法页里命令路径开头那个词(形如 "aix help [options]")都用它
    internal const string ProgramName = "aix";

    // basedir:环境变量 BASEDIR(设了就按当前目录补全成绝对路径),没设就是脚下目录;
    // 它同时是业务命令的扫描根——设了环境变量,命令也跟着去那个目录找
    private static string Basedir =>
        Environment.GetEnvironmentVariable(BasedirEnv) is { Length: > 0 } env
            ? Path.GetFullPath(env)
            : Directory.GetCurrentDirectory();

    // args 规则:
    // option: 使用 -- 前缀, 同键可重复, 重复即数组 (如 --items=a --items=b)
    // command: 无前缀的单词
    // 例子:
    // aix server --name=game start
    // aix help server start (help 的路径词由 help 自己在构造时转成 --commands 选项,最后一段可以是动作)
    public static Task<int> Main(string[] args)
    {
        Logo.Print();
        return Run(args);
    }

    internal static async Task<int> Run(string[] args)
    {
        // AppContext.BaseDirectory: aix.exe 所在目录
        // basedir: aix.exe 运行时所在目录(一般来说是应用所在目录)
        var basedir = Basedir;
        var ctx = new Context(basedir, args);
        try
        {
            // aix 自加载
            SelfLoad(ctx);
            // 加载其他命令
            DiscoverCommands(ctx);
            return await Runner.Execute(ctx);
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页(完整路径)并附在后面。
            // 经 Command.WriteError 写 stderr——输出不依赖 Context
            if (e.Command is { } cmd)
            {
                Command.WriteError(
                    $"{ProgramName}: {e.Message}, try '{ProgramName} help {cmd.Path}'");
                Command.WriteError(Usage.Build(cmd, ProgramName));
            }
            else
            {
                Command.WriteError($"{ProgramName}: {e.Message}, try '{ProgramName} help'");
            }

            return Command.Invalid;
        }
        catch (Exception e)
        {
            // 运行错:动作执行中/扫描中抛的异常在这里收口,退 1(用法错才是 2)。
            // 每行都带 aix: 前缀,按前缀筛日志不漏行:
            // - 扫描查出的问题(ScanProblemsException)一条一行,每行自成一个问题描述,不带类型名
            // - 其余异常第一行前面带异常类型(排障线索),消息有几行就跟几行
            // 排障需要完整堆栈时设 AIX_DEBUG 环境变量(名字带前缀:DEBUG 本身太常见,容易被误开)
            var debug = Environment.GetEnvironmentVariable(DebugEnv) is { Length: > 0 };
            var text = debug
                ? e.ToString()
                : e is ScanProblemsException ? e.Message : $"{e.GetType().Name}: {e.Message}";
            foreach (var line in text.Split('\n'))
                Command.WriteError($"{ProgramName}: {line.TrimEnd('\r')}");
            return Command.Error;
        }
    }

    // aix 自己的命令(help/version)在 aix.dll 里:不等扫描,先按真实 Type 解析登记;
    // 之后扫描 exe 旁目录时 aix.dll 照样被读到,同一条命令再登记一次,按命令身份相等跳过(见 Context.AddCommands)。
    // 用扫描侧同一个 BuildTree 建树,完整路径(Path)在建树时回填。
    // 这棵树只有 aix.dll 里的命令;收集表按类全名建键,与 BuildTree 按父类型全名找父节点同一口径。
    // aix 自己的命令违反契约是 aix 自身的错:Resolve 抛了直接冒到 Run 收口,不进扫描的问题单子
    private static void SelfLoad(Context ctx)
    {
        var commands = new Dictionary<string, CommandInfo>();
        foreach (var type in typeof(Aix).Assembly.GetTypes())
            if (Discover.Resolve(type) is { } cmd)
                commands.Add(cmd.Classname, cmd);

        ctx.AddCommands([.. Discover.BuildTree(commands).Values]);
    }

    // 扫描部署目录里全部 dll 的命令:各 dll 认出的命令收进同一张表,查出的问题收进同一张单子——
    // 全部扫完一次报(一个问题一行),有问题就不启动;没问题才建树,只有根命令进命令表(子命令住父节点的 Subs)
    private static void DiscoverCommands(Context ctx)
    {
        // 扫描本次启动要加载的程序集，建立基本信息；部署有问题（同一个程序集带了不止一份等）直接报错，不启动
        var metas = Metadata.Scan([AppContext.BaseDirectory, ctx.Basedir]);
        var pool = metas.Select(m => m.Dll).Concat(Defaults.FrameworkAssemblies());
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        var problems = new List<string>();
        foreach (var meta in metas)
            ScanAssembly(mlc, meta, commands, problems);

        if (problems.Count > 0) throw new ScanProblemsException(problems);

        ctx.AddCommands([.. Discover.BuildTree(commands).Values]);
    }

    // 读一个 dll 的类型交给 Discover:类型读不出来的 dll 记一条问题,不耽误别的 dll 继续扫
    private static void ScanAssembly(MetadataLoadContext mlc, Metadata meta,
        Dictionary<string, CommandInfo> commands, List<string> problems)
    {
        Type[] types;
        try
        {
            using var stream = File.OpenRead(meta.Dll);
            types = mlc.LoadFromStream(stream).GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            // 它的消息把每个加载失败的原因各占一行,这里取出来去重后压成一行
            var reasons = e.LoaderExceptions.OfType<Exception>().Select(x => x.Message).Distinct();
            problems.Add($"cannot load types of '{meta.Dll}': {string.Join("; ", reasons)}");
            return;
        }
        catch (Exception e)
        {
            problems.Add($"cannot load types of '{meta.Dll}': {(e.InnerException ?? e).Message}");
            return;
        }

        Discover.Scan(types, commands, problems);
    }
}
