using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli;

internal static class Aix
{
    private const string DebugEnv = "AIX_DEBUG";

    // 程序名:报错行的前缀、用法页里命令路径开头那个词(形如 "aix help [options]")都用它
    internal const string ProgramName = "aix";

    public static async Task<int> Main(string[] args)
    {
        var logo = Logo.Render();
        if (logo != null) Output.WriteLine(logo);

        CommandScope? scope = null;
        try
        {
            scope = Start(args);
            return await scope.Execute();
        }
        catch (UsageException e)
        {
            // 用法错:一行错误加提示;知道是哪条命令出的错,提示指向它的用法页(完整路径)并附在后面。
            if (e is CommandUsageException { Command: var cmd })
            {
                Output.WriteError($"{ProgramName}: {e.Message}, try '{ProgramName} help {cmd.Path}'");
                Output.WriteError(Usage.Build(cmd, ProgramName, scope?.Context.Commands));
            }
            else
            {
                Output.WriteError($"{ProgramName}: {e.Message}, try '{ProgramName} help'");
            }

            return Command.Invalid;
        }
        catch (Exception e)
        {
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

    // 扫描放在同步方法里，避免调试版本的异步状态机一直留着启动时的程序集。
    private static CommandScope Start(string[] args)
    {
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, Directory.GetCurrentDirectory()]);
        var commands = Discover.Publish(assemblies);
        return new CommandScope(args, assemblies, commands);
    }
}
