using System.Reflection;
using System.Runtime.Loader;
using Aix.Cli.Commands;

namespace Aix.Cli;

/// <summary>
///     aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块，
///     按第一个无前缀参数分发，help/version 也是其中两条普通命令。
///     分发逻辑全在 <see cref="Run" /> 里，不碰 Console 全局状态——
///     输出流和退出码都从参数进出，测试可以直接调用。
/// </summary>
internal static class Aix
{
    private const string OptionPrefix = "--";
    private const string HelpCommand = "help";

    // 解析用户输入的命令
    // 用户输入的命令必须是有序的,参数可以无需
    // 以下几种顺序都可以:
    // aix <command> [action] [[--key=val] ...]
    // aix [[--key=val] ...] <command> [action]
    // aix <command> [[--key=val] ...] [action]
    // 但 [action] 在 <command> 前面不行,如:
    // aix ... [action] <command> ...
    // command: 命令名 , 必须能对应上某一个 [Command] 注解所标注的类, 否则会报错
    // action : 第二个必须是 [Action] 注解标注的方法名. 如果没有输入 action 则会找 [Action(true)] 的方法
    // 参数即对应 action 标注的方法的参数,按参数名赋值,而不是顺序;
    // 例外: action 方法末参若是 string[],动作词之后剩下的裸词按顺序全进它(不是选项)
    private static (List<string>, Dictionary<string, string>) ParseArgs(string[] args)
    {
        var commands = new List<string>();
        // 选项按参数名绑定,大小写不敏感:命令行敲 --Node 也能对上参数 node
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var arg in args)
            if (!arg.StartsWith(OptionPrefix))
            {
                commands.Add(arg);
            }
            else
            {
                // --key=value -> key=value
                var body = arg[2..];
                var pos = body.IndexOf('=');
                if (pos < 0) options[body] = "true";
                else options[body[..pos]] = body[(pos + 1)..];
            }

        return (commands, options);
    }

    // args 规则:
    // option: 使用 -- 前缀
    // command: 无前缀的单词
    public static Task<int> Main(string[] args)
    {
        Logo.Print();
        return Run(args, Console.Out, Console.Error);
    }

    internal static async Task<int> Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        // basedir:环境变量 BASEDIR(设了就按当前目录补全成绝对路径),没设就是脚下目录;
        // 它同时是业务命令的扫描根——设了环境变量,命令也跟着去那个目录找
        var basedir = Environment.GetEnvironmentVariable("BASEDIR") is { Length: > 0 } env
            ? Path.GetFullPath(env)
            : Directory.GetCurrentDirectory();

        var (words, options) = ParseArgs(args);

        // aix help <command> = 查单条命令的用法:<command> 是裸词,轮不到动作匹配,
        // 入口把它翻译成 --command 选项递给 help 命令(选项表才是命令输入的正门)
        if (words.Count == 2 && words[0] == HelpCommand)
        {
            options["command"] = words[1];
            words = [HelpCommand];
        }

        var commands = Discover.Scan(basedir);
        // 扫描跳过的原生 dll 报一声:跳是正常行为,但静默跳过会让"命令没扫到"变成悬案
        if (Discover.NonManaged.Count > 0)
            stderr.WriteLine(
                $"aix: note: skipped non-managed or unreadable dlls: {string.Join(", ", Discover.NonManaged.Select(Path.GetFileName))}");
        var ctx = new Context(basedir, stdout, stderr, commands);

        // 分目录部署(libs/apps):命令 dll 的依赖可能躺在另一个子目录里,
        // Default ALC 按自己的规则找不到(实测);解析失败时来扫描过的目录里按文件名兜底
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            foreach (var dir in Discover.Dirs)
            {
                var path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };

        try
        {
            // 裸跑(顶多带 --help 这类旗子)= 想看用法;这些选项没有收件人,不往 help 传
            if (words.Count == 0)
                return await Runner.Execute(commands[HelpCommand], [], [], ctx);

            // 未知命令 = 用法错:一行错误加提示,退出码 2(运行错才是 1);
            // 不做成 Invalid 命令类——名字没找到是分发环节的事,不是一条命令
            if (!commands.TryGetValue(words[0], out var cmd))
            {
                ctx.WriteError($"aix: unknown command '{words[0]}', try 'aix help'");
                return Command.Invalid;
            }

            return await Runner.Execute(cmd, words.Skip(1).ToList(), options, ctx);
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页并附在后面
            if (e.Command is { } cmd)
            {
                ctx.WriteError($"aix: {e.Message}, try 'aix help {cmd.Name}'");
                ctx.WriteError(Usage.Build(cmd));
            }
            else
            {
                ctx.WriteError($"aix: {e.Message}, try 'aix help'");
            }

            return Command.Invalid;
        }
        catch (Exception e)
        {
            // 运行错:动作执行中抛的异常在这里收口,一行错误退 1(用法错才是 2);
            // 排障需要完整堆栈时设 AIX_DEBUG 环境变量(名字带前缀:DEBUG 本身太常见,容易被误开)
            var debug = Environment.GetEnvironmentVariable("AIX_DEBUG") is { Length: > 0 };
            ctx.WriteError(debug ? $"aix: {e}" : $"aix: {e.GetType().Name}: {e.Message}");
            return Command.Err;
        }
    }
}
