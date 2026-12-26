namespace Aix.Alc;

// 汇总本次程序集扫描或命令发现中遇到的错误。
public sealed class AssemblyScanException(IReadOnlyList<string> problems)
    : Exception(string.Join('\n', problems))
{
    // 本次检查发现的问题，每项对应一条错误信息。
    public IReadOnlyList<string> Problems { get; } = [.. problems];
}
