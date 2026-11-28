using System.Diagnostics.CodeAnalysis;
using Aix.Alc;
using Aix.Cli.Commands;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli;

/// <summary>
///     aix 命令行工具的入口：扫描脚下目录与 exe 旁目录的 [Command] 模块，
///     按开头的裸词分发（命令名后可以逐级跟子命令名），help/version 也是其中两条普通命令。
///     分发在 <see cref="Run" /> 里：切词（纯词法，在 <see cref="Context" /> 里做）→ 扫描命令 → 逐词吃头下钻 →
///     交给 Runner 挑动作执行，输出经 Logger 写到控制台。
/// </summary>
internal static class Aix
{
    private const string BasedirEnv = "BASEDIR";
    private const string DebugEnv = "AIX_DEBUG";

    private const string HelpCommand = "help";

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
    // aix help server start (help 的路径词由分发翻译成 --commands 选项,最后一段可以是动作)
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
            // 业务目录里有问题的文件已逐个跳过, 原因逐条打出来, 不阻断 aix 自己的使用
            foreach (var problem in Assemblies.Scan(basedir))
                Logger.WriteError($"aix: {problem}");

            var ctx = new Context(basedir, args);
            if (!FindCommand(ctx, out var cmd)) return Command.Invalid;
            return await Runner.Execute(cmd, ctx);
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
            // 运行错:动作执行中/扫描中抛的异常在这里收口,一行错误退 1(用法错才是 2);
            // 排障需要完整堆栈时设 AIX_DEBUG 环境变量(名字带前缀:DEBUG 本身太常见,容易被误开)
            var debug = Environment.GetEnvironmentVariable(DebugEnv) is { Length: > 0 };
            Logger.WriteError(debug ? $"aix: {e}" : $"aix: {e.GetType().Name}: {e.Message}");
            return Command.Error;
        }
    }

    private static bool FindCommand(Context ctx, [MaybeNullWhen(false)] out CommandInfo cmd)
    {
        // 第一个裸词是命令;零词 = 没问任何事,默认给 help 的根清单
        //(没有 --help 选项:help 是命令;零词带的选项没人认领,照常按用法错报)
        var command = ctx.PopWord() ?? HelpCommand;

        // 未知命令 = 用法错:一行错误加提示,退出码 2(运行错才是 1);
        if (ctx.FindCommand(command) is not { } c)
        {
            Logger.WriteError($"aix: unknown command '{command}', try 'aix help'");
            cmd = null;
            return false;
        }

        cmd = c;
        // 从 words 中查找最后一个 CommandInfo 实例，并交给 Runner 执行
        // 用来支持: aix admin sys info 这种无限层级的命令风格
        // 在上面例子中 admin, sys 都是 Command, info 是 action
        while (
            ctx.PeekWord() is { } head
            && cmd.Subs.FirstOrDefault(s =>
                string.Equals(s.Name, head, NoCase)
            ) is { } sub
        )
        {
            ctx.PopWord();
            cmd = sub;
        }

        // 因为最终被执行的必须是 [Command] 类的某个具体 [Action] 方法
        // 如果挑选出来的 [Command] 没有 [Action] 方法，则会无法执行
        // 所以这里要判断挑选出来的 [Command] 的 Action 数量，进行前置判断
        if (cmd.Actions.Count != 0) return true;

        var message = ctx.PeekWord() is { } word
            ? $"unknown sub command '{word}' for command '{cmd.Path}'"
            : $"command '{cmd.Path}' requires a sub command";

        throw new UsageException(message, cmd);
    }
}
