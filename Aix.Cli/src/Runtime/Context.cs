using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 一次命令执行的随身环境:basedir + 命令清单——aix 全局安装后不住在部署目录,
// 命令要摸外界只能靠它。只装每条命令都一样、与本次命令行输入无关的东西;
// 命令自己的输入走动作方法的参数,原始解析字典不进来(不给字符串取值留后门);
// 终端输出走 Logger,Context 不当输出通道
public sealed class Context(
    string basedir,
    // 所有命令列表
    Dictionary<string, CommandInfo> commands)
{
    public string Basedir { get; init; } = basedir;

    // 全量命令表:help 这类要列清单的命令从这儿读
    public Dictionary<string, CommandInfo> Commands { get; } = commands;
}
