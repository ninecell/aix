namespace Aix.Cmd.Runtime;

// 表示命令声明不符合要求，例如动作签名无效或命令名含空白字符。
// 说明：扫描时会汇总各类型的错误，单个类型出错不影响后续检查。
internal sealed class ContractException(string message) : Exception(message);

// 表示某个已识别的命令用法有误。
// 说明：错误中保留命令信息，以便同时显示正确用法。
internal sealed class CommandUsageException(string message, CommandInfo command) : UsageException(message)
{
    // 发生用法错误的命令。
    internal CommandInfo Command { get; } = command;
}
