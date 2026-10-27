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
    private const string DefaultCommand = "help";

    private static (string, Dictionary<string, string>) ParseArgs(string[] args)
    {
        var commands = new List<string>();
        var options = new Dictionary<string, string>();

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

        return commands.Count switch
        {
            1 => (commands[0], options),
            _ => (DefaultCommand, options)
        };
    }

    // args 规则:
    // option: 使用 -- 前缀
    // command: 无前缀的单词
    public static int Main(string[] args)
    {
        Logo.Print();
        return Run(args, Console.Out, Console.Error);
    }

    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        // 扫描根 = 当前目录(业务命令在脚下,内建命令由 Discover 自己再扫 exe 旁)
        var commands = Discover.Scan(Directory.GetCurrentDirectory());
        var (command, options) = ParseArgs(args);
        var ctx = new Context(stdout, stderr, commands);

        // 未知命令 = 用法错:一行错误加提示,退出码 2(运行错才是 1);
        // 不做成 Invalid 命令类——名字没找到是分发环节的事,不是一条命令
        if (commands.TryGetValue(command, out var cmd))
            return Runner.Execute(cmd, options, ctx);
        stderr.WriteLine($"aix: unknown command '{command}', try 'aix help'");
        return 2;
    }
}
