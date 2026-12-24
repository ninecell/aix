using System.Reflection;
using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli;

// aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块
// aix 程序集将由 dotnet 直接启动，所以该程序集将被 Default ALC 持有, 不可热更
internal static class Aix
{
    private const string DebugEnv = "AIX_DEBUG";

    // 程序名:报错行的前缀、用法页里命令路径开头那个词(形如 "aix help [options]")都用它
    internal const string ProgramName = "aix";

    // args 规则:
    // option: 使用 -- 前缀, 同键可重复, 重复即数组 (如 --items=a --items=b)
    // command: 无前缀的单词
    // 例子:
    // aix server start --name=game
    // aix help server start (help 自己解释目标路径，最后一段可以是动作)
    public static async Task<int> Main(string[] args)
    {
        var logo = Logo.Render();
        if (logo != null) Output.WriteLine(logo);

        try
        {
            // 扫描本次启动要加载的程序集，建立基本信息；
            // 部署有问题（同一个程序集带了不止一份等）直接报错，不启动
            Metadata.Scan([AppContext.BaseDirectory, Directory.GetCurrentDirectory()]);
            DiscoverCommands();
            return await Execute(args);
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页(完整路径)并附在后面。
            if (e is CommandUsageException { Command: var cmd })
            {
                Output.WriteError($"{ProgramName}: {e.Message}, try '{ProgramName} help {cmd.Path}'");
                Output.WriteError(Usage.Build(cmd, ProgramName));
            }
            else
            {
                Output.WriteError($"{ProgramName}: {e.Message}, try '{ProgramName} help'");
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
                : e is AssemblyScanException
                    ? e.Message
                    : $"{e.GetType().Name}: {e.Message}";
            foreach (var line in text.Split('\n'))
                Output.WriteError($"{ProgramName}: {line.TrimEnd('\r')}");
            return Command.Error;
        }
    }

    internal static async Task<int> Execute(string[] args)
    {
        var commands = Commands.Current;
        AssemblyContext? context = null;
        ContextAccess? access = null;
        try
        {
            var ctx = new CommandContext(args, commands.Roots);
            return await CommandRunner.Execute(ctx, Resolve);
        }
        finally
        {
            // 要等异步动作返回才能卸载。
            using (access)
            {
                context?.Dispose();
            }
        }

        Assembly Resolve(CommandInfo cmd)
        {
            var self = typeof(Aix).Assembly;
            if (cmd.AsmName == self.GetName().Name) return self;

            var registry = AssemblyRegistry.Current;
            if (commands.Version != registry.Id) throw new InvalidOperationException("Command catalog is out of date");
            var meta = registry.Get(cmd.AsmName)
                       ?? throw new Exception($"assembly '{cmd.AsmName}' is not registered");
            var file = meta.Dll;
            if (Defaults.TryLoad(file) is { } existing)
            {
                if (existing.ManifestModule.ModuleVersionId != meta.Guid)
                    throw new FileLoadException($"Default assembly mismatch: {file}");
                return existing;
            }

            var plan = AssemblyPlan.FromSnapshot(registry, [file], typeof(Command).Assembly);
            context = ContextRegistry.CreateTemporary(cmd.Path, plan);
            access = ContextRegistry.Acquire(context.Id);
            return context.Require(file);
        }
    }

    // aix 自己的命令在 aix.dll 里:不等扫描,先按真实 Type 解析登记;
    // 之后扫描 exe 旁目录时 aix.dll 照样被读到,同一条命令再登记一次,按命令身份相等跳过(见 Discover.Merge)。
    // 用扫描侧同一个 BuildTree 建树,完整路径(Path)在建树时回填。
    // 这棵树只有 aix.dll 里的命令;收集表按类全名建键,与 BuildTree 按父类型全名找父节点同一口径。
    // aix 自己的命令违反契约是 aix 自身的错:Resolve 抛了直接冒到 Run 收口,不进扫描的问题单子
    private static Dictionary<string, CommandInfo> BuiltinCommands()
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        foreach (var type in typeof(Aix).Assembly.GetTypes())
            if (Discover.Resolve(type) is { } cmd)
                commands.Add(cmd.Classname, cmd);

        return Discover.BuildTree(commands);
    }

    // 扫描部署目录里全部 dll 的命令:各 dll 认出的命令收进同一张表,查出的问题收进同一张单子——
    // 全部扫完一次报(一个问题一行),有问题就不启动;没问题才建树,只有根命令进命令表(子命令住父节点的 Children)
    private static void DiscoverCommands()
    {
        var registry = AssemblyRegistry.Current;
        var problems = new List<string>();
        var commands = new Dictionary<string, CommandDeclaration>();
        using (var types = TypeScanner.ScanSnapshot(registry, problems: problems))
        {
            Discover.Scan(types, commands, problems);
        }

        if (problems.Count > 0) throw new AssemblyScanException(problems);

        var tree = Discover.BuildTree(commands);
        var builtin = BuiltinCommands();
        Discover.Merge(builtin, tree);
        Commands.Publish(builtin, registry.Id);
    }
}
