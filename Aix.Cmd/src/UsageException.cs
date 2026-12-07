namespace Aix.Cmd;

// 命令自行检查输入时抛出，程序入口按用法错误退出，不当作执行失败。
public class UsageException(string message) : Exception(message);
