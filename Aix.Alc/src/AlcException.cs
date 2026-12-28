namespace Aix.Alc;

// 报告程序集装载相关的错误，或汇总扫描时发现的问题。
public class AlcException : Exception
{
    // 报告单个错误，保留引发错误的原始异常。
    public AlcException(string message, Exception? innerException = null) : base(message, innerException) { }

    // 汇总本次检查发现的全部问题，每条问题占一行。
    public AlcException(IReadOnlyList<string> problems) : base(string.Join('\n', problems))
    {
        Problems = [.. problems];
    }

    // 扫描汇总的问题清单。直接用错误消息创建异常时为空。
    public IReadOnlyList<string> Problems { get; } = [];
}
