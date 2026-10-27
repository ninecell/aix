namespace Aix.Cli.Commands;

// 一次命令执行的随身环境:输出流 + 命令清单——aix 全局安装后不住在部署目录,
// 命令要摸外界只能靠它。只装每条命令都一样、与本次命令行输入无关的东西;
// 命令自己的输入走 [Option] 属性,原始解析字典不进来(不给字符串取值留后门)
public sealed class Context(TextWriter stdout, TextWriter stderr,
    Dictionary<string, CommandInfo> commands)
{
    public TextWriter Stdout { get; } = stdout;

    public TextWriter Stderr { get; } = stderr;

    public Dictionary<string, CommandInfo> Commands { get; } = commands;
}
