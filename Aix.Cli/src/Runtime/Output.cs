using System.Text;

namespace Aix.Cli.Runtime;

// 收集当前异步调用通过 Output 写入的标准输出和错误输出。
// 说明：不替换进程的控制台输出流，也不会截获直接写入控制台的内容。
internal sealed class Output : IDisposable
{
    // 当前异步调用正在使用的输出收集器。
    private static readonly AsyncLocal<Output?> Current = new();
    // 本次收集结束后需要恢复的外层收集器。
    private readonly Output? _previous = Current.Value;
    // 保护并发写入和关闭操作，避免返回不完整的行。
    private readonly Lock _gate = new();
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _error = new();
    // 本次收集是否已结束。结束后不再接收后台任务写入的内容。
    private bool _closed;

    // 开始收集当前异步调用的输出，暂时替代外层收集器。
    internal Output()
    {
        Current.Value = this;
    }

    // 向当前收集器写一行文本，未启用收集时写入标准输出。
    internal static void WriteLine(string? text)
    {
        if (Current.Value is { } capture) capture.Append(capture._output, text);
        else Console.Out.WriteLine(text);
    }

    // 向当前收集器写一行错误信息，未启用收集时写入错误输出。
    internal static void WriteError(string? text)
    {
        if (Current.Value is { } capture) capture.Append(capture._error, text);
        else Console.Error.WriteLine(text);
    }

    // 向指定缓冲区写入完整的一行，收集结束后忽略新内容。
    private void Append(StringBuilder buffer, string? text)
    {
        // 后台任务会继承 AsyncLocal。收集结束后的输出应丢弃，不能追加到结果或转写到控制台。
        lock (_gate)
        {
            if (_closed) return;
            buffer.AppendLine(text);
        }
    }

    // 停止接收新内容，返回已经收集的标准输出和错误输出。
    internal (string Output, string Error) Finish()
    {
        lock (_gate)
        {
            _closed = true;
            return (_output.ToString(), _error.ToString());
        }
    }

    // 结束本次收集，恢复外层调用的输出目标。
    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
        }

        Current.Value = _previous;
    }
}
