namespace Aix.Alc;

// 扫描查出的问题清单:全部查完一次报,一条问题一行(消息就是这几行拼起来的)。
// 单独立一个类型,读到它的人才认得出"这是一份清单":每一行自成一个问题描述,不是一句话被折成了几行
public sealed class ScanProblemsException(IReadOnlyList<string> problems)
    : Exception(string.Join('\n', problems))
{
    // 查出的问题,一条一个
    public IReadOnlyList<string> Problems { get; } = [.. problems];
}
