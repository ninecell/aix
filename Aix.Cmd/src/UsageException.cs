namespace Aix.Cmd;

// 表示命令行输入不符合用法要求。
// 说明：命令自行校验输入时也可抛出此异常，以区别于执行失败。
public class UsageException(string message) : Exception(message);
