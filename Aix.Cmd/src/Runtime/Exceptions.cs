namespace Aix.Cmd.Runtime;

// 命令类违反契约(扫描期校验抛出):不是 Command 的子类、动作签名不合法、名字带空白等。
// 扫描时会汇总这些错误，不会因为一条命令有问题就跳过后面的类型。
internal sealed class ContractException(string message) : Exception(message);

// 用法错(命令行输入没对上动作的参数表):程序入口统一接住,打成一行错误加提示,退出码 2;
// Command = 出错的命令,接住时顺带把它的用法页打出来,错误信息旁边直接能看到正确用法
internal sealed class CommandUsageException(string message, CommandInfo command) : UsageException(message)
{
    internal CommandInfo Command { get; } = command;
}
