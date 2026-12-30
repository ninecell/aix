using Aix.Alc;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli;

// 处理命令行输入，执行命令并报告错误。
internal static class Aix
{
    // 控制是否输出完整异常信息的环境变量名。
    // 说明：值非空时输出异常堆栈，用法错误仍只显示错误提示和相关帮助。
    private const string AixDebug = "AIX_DEBUG";

    // 错误提示和用法页中显示的程序名。
    internal const string ProgramName = "aix";

    // 扫描程序目录和工作目录中的命令，执行所选动作并返回退出码。
    // 说明：用法错误返回 2，其他异常返回 1。
    public static async Task<int> Main(string[] args)
    {
        var logo = Logo.Render();
        if (logo != null) Output.WriteLine(logo);

        try
        {
            using var registration = Initialize();
            using var commands = Commands.Scan(Assemblies.Current);
            return await commands.Execute(new CommandContext(args));
        }
        catch (UsageException e)
        {
            // 已确定出错命令时，才能给出完整的帮助路径和对应的用法页。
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
            var debug = Environment.GetEnvironmentVariable(AixDebug) is { Length: > 0 };
            var text = debug
                ? e.ToString()
                : e is AlcException { Problems.Count: > 0 }
                    ? e.Message
                    : $"{e.GetType().Name}: {e.Message}";
            foreach (var line in text.Split('\n'))
                Output.WriteError($"{ProgramName}: {line.TrimEnd('\r')}");
            return Command.Error;
        }
    }

    // 递归扫描程序目录和当前工作目录，登记进程的初始程序集集合。
    // 注意：释放返回的对象会结束本次登记，即使期间已切换到新的程序集集合。
    // 说明：同步完成扫描，避免 Main 等待命令结束时仍持有已被替换的集合。
    private static IDisposable Initialize()
    {
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, Directory.GetCurrentDirectory()]);
        return ProcessAssemblies.Register(assemblies);
    }
}
