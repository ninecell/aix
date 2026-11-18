using System.Reflection;
using System.Runtime.Loader;
using Aix.Cli.Commands;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli;

/// <summary>
///     aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块，
///     按开头的裸词分发（命令名后可以逐级跟子命令名），help/version 也是其中两条普通命令。
///     分发在 <see cref="Run" /> 里：切词（纯词法，见 <see cref="ParseArgs" />）→ 扫描命令 → 逐词吃头下钻 →
///     交给 Runner 挑动作执行，输出经 Context 写到控制台。
/// </summary>
internal static partial class Aix
{
    private const string BasedirEnv = "BASEDIR";
    private const string DebugEnv = "AIX_DEBUG";
    private const string HelpCommand = "help";

    // basedir:环境变量 BASEDIR(设了就按当前目录补全成绝对路径),没设就是脚下目录;
    // 它同时是业务命令的扫描根——设了环境变量,命令也跟着去那个目录找
    private static string Basedir =>
        Environment.GetEnvironmentVariable(BasedirEnv) is { Length: > 0 } env
            ? Path.GetFullPath(env)
            : Directory.GetCurrentDirectory();

    // args 规则:
    // option: 使用 -- 前缀
    // command: 无前缀的单词
    // 都支持多个值, 例子:
    // aix server --node=game start
    // aix player list --node=game
    public static Task<int> Main(string[] args)
    {
        Logo.Print();
        AssemblyLoadContext.Default.Resolving += ResolveFromScannedDirs;
        return Run(args);
    }

    internal static async Task<int> Run(string[] args)
    {
        var basedir = Basedir;
        var (words, options) = ParseArgs(args);

        try
        {
            var (commands, bad) = Discover.Scan(basedir);
            var ctx = new Context(basedir, commands);
            // 扫描跳过的原生 dll 报一声:跳是正常行为,但静默跳过会让"命令没扫到"变成悬案
            if (bad.Count > 0)
            {
                var names = string.Join(", ", bad.Select(Path.GetFileName));
                ctx.WriteLine($"aix: bad or native dll found: {names}");
            }

            string command;
            if (words.Count > 0)
            {
                // 第一个裸词是命令,吃掉头
                command = words[0];
                words.RemoveAt(0);
            }
            else
            {
                // 零词 = 没问任何事:给根清单(help 的默认动作就是它);带的选项没有收件人,一并丢弃
                command = HelpCommand;
                options.Clear();
            }

            // 未知命令 = 用法错:一行错误加提示,退出码 2(运行错才是 1);
            // 不做成 Invalid 命令类——名字没找到是分发环节的事,不是一条命令
            if (commands.TryGetValue(command, out var cmd))
            {
                // 子命令下钻:命令词之后正好是当前节点的子命令名时进它,每进一层吃掉头一个词
                //(逐级,忽略大小写——与动作/选项同一口径),停下后剩下的词才轮到 Runner 挑动作
                while (words.Count > 0
                       && cmd.Subs.FirstOrDefault(s =>
                           string.Equals(s.Name, words[0], StringComparison.OrdinalIgnoreCase)) is { } sub)
                {
                    cmd = sub;
                    words.RemoveAt(0);
                }

                return await Runner.Execute(cmd, words, options, ctx);
            }

            ctx.WriteError($"aix: unknown command '{command}', try 'aix help'");
            return Command.Invalid;
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页(完整路径)并附在后面。
            // 错误收口直接写 Console.Error(Context 是它的薄封装,这里 ctx 可能还没造出来)
            var err = Console.Error;
            if (e.Command is { } cmd)
            {
                err.WriteLine($"aix: {e.Message}, try 'aix help {cmd.Path}'");
                err.WriteLine(Usage.Build(cmd));
            }
            else
            {
                err.WriteLine($"aix: {e.Message}, try 'aix help'");
            }

            return Command.Invalid;
        }
        catch (Exception e)
        {
            // 运行错:动作执行中/扫描中抛的异常在这里收口,一行错误退 1(用法错才是 2);
            // 排障需要完整堆栈时设 AIX_DEBUG 环境变量(名字带前缀:DEBUG 本身太常见,容易被误开)
            var debug = Environment.GetEnvironmentVariable(DebugEnv) is { Length: > 0 };
            Console.Error.WriteLine(debug ? $"aix: {e}" : $"aix: {e.GetType().Name}: {e.Message}");
            return Command.Err;
        }
    }

    // 临时:按模块分目录部署时(libs/Aix.Hosting/、libs/Aix.Core/ ...),命令 dll 的依赖在别的子目录,
    // 默认 ALC 自己找不到;找不到时到扫描过的目录里按文件名找。
    // 代价:默认 ALC 找不到的名字都会来这里找(包括 apps/ 下的业务 dll),本该报"找不到"的会悄悄多装一份;
    // 等 Hosting 那边"启动时先装好框架依赖链、业务 ALC 不再回落到默认 ALC"落地后,再定它的去留
    private static Assembly? ResolveFromScannedDirs(AssemblyLoadContext _, AssemblyName name)
    {
        foreach (var dir in Discover.Dirs)
        {
            var path = Path.Combine(dir, name.Name + ".dll");
            if (File.Exists(path)) return Assembly.LoadFrom(path);
        }

        return null;
    }
}
