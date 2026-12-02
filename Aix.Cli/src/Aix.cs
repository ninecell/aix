using Aix.Alc;
using Aix.Cli.Commands;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli;

// aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块，
// 按开头的裸词分发（命令名后可以逐级跟子命令名），help/version 也是其中两条普通命令。
// Run 负责准备和兜底：切词（纯词法，在 Context 里做）→ 自加载内建命令 → 扫描登记 → 发现命令，
// 然后交给 Runner：逐词吃头下钻到命令/子命令 → 创建 → 挑动作 → 绑参数 → 执行，输出经 Logger 写到控制台；
// 过程中抛出的用法错、运行错都回到 Run 里，收口成一行错误和退出码。
internal static class Aix
{
    private const string BasedirEnv = "BASEDIR";
    private const string DebugEnv = "AIX_DEBUG";


    // 环境变量 DOTNET_MODIFIABLE_ASSEMBLIES 的 key
    // 在开发环境中设置 DOTNET_MODIFIABLE_ASSEMBLIES=debug
    // 可以使用 dotnet watch + .NET 官方的原地更新(MetadataUpdater.ApplyUpdate)
    // 手段让服务器自动加载修改后的程序
    private const string EnvModifiableAssembly = "DOTNET_MODIFIABLE_ASSEMBLIES";
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;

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
        try
        {
            var ctx = new Context(basedir, args);
            // aix 自加载
            SelfLoad(ctx);

            // 扫描本次启动要加载的程序集，建立基本信息；部署有问题（同一个程序集带了不止一份等）直接报错，不启动
            var metas = Metadata.Scan([AppContext.BaseDirectory, basedir]);
            var commands = Discover.Scan(metas);
            ctx.AddCommands([.. commands.Values]);
            return await Runner.Execute(ctx);
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页(完整路径)并附在后面。
            // 经 Logger 写 stderr——输出不依赖 Context,ctx 可能还没造出来
            if (e.Command is { } cmd)
            {
                Logger.WriteError($"aix: {e.Message}, try 'aix help {cmd.Path}'");
                Logger.WriteError(Usage.Build(cmd));
            }
            else
            {
                Logger.WriteError($"aix: {e.Message}, try 'aix help'");
            }

            return Command.Invalid;
        }
        catch (Exception e)
        {
            // 运行错:动作执行中/扫描中抛的异常在这里收口,退 1(用法错才是 2)。
            // 消息可能有好几行(扫描把查出的问题一次报全, 一个问题一行), 每行都带 aix: 前缀, 按前缀筛日志不漏行;
            // 排障需要完整堆栈时设 AIX_DEBUG 环境变量(名字带前缀:DEBUG 本身太常见,容易被误开)
            var debug = Environment.GetEnvironmentVariable(DebugEnv) is { Length: > 0 };
            var text = debug ? e.ToString() : $"{e.GetType().Name}: {e.Message}";
            foreach (var line in text.Split('\n'))
                Logger.WriteError($"aix: {line.TrimEnd('\r')}");
            return Command.Error;
        }
    }

    private static void SelfLoad(Context ctx)
    {
        var assembly = typeof(Aix).Assembly;
        // 宿主给的 Location 保留启动时的写法(经短路径启动就是短路径),先统一成全路径(短名展开、斜杠统一)
        var file = Path.GetFullPath(assembly.Location);

        // 用扫描侧同一个 BuildTree 给 aix.dll 自己的命令另建一棵树,完整路径(Path)在建树时回填。
        // 这棵树只有 aix.dll 里的命令;收集表按类全名建键,与 BuildTree 按父类型全名找父节点同一口径
        var commands = new Dictionary<string, CommandInfo>();
        foreach (var type in assembly.GetTypes())
            if (Discover.Resolve(type, file) is { } cmd)
                commands.Add(cmd.Classname, cmd);

        ctx.AddCommands([.. Discover.BuildTree(commands).Values]);
    }
}
