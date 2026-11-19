namespace Aix.Cli.Core;

// 用法错(命令行输入没对上动作的参数表):Aix.Run 统一接住,打成一行错误加提示,退出码 2;
// Command = 出错的命令,接住时顺带把它的用法页打出来,错误信息旁边直接能看到正确用法
public sealed class UsageException(string message, CommandInfo? command = null) : Exception(message)
{
    public CommandInfo? Command { get; } = command;
}
