using System.Text;

namespace Aix.Cli.Runtime;

// 只收本次命令的输出，不替换进程的 Console。命令可以并行发起多个异步操作。
internal sealed class CommandOutput : IDisposable
{
    private static readonly AsyncLocal<CommandOutput?> Current = new();
    private readonly CommandOutput? _previous = Current.Value;
    private readonly Lock _gate = new();
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _error = new();
    private bool _closed;

    internal CommandOutput()
    {
        Current.Value = this;
    }

    internal static void WriteLine(string? text)
    {
        if (Current.Value is { } capture) capture.Append(capture._output, text);
        else Console.Out.WriteLine(text);
    }

    internal static void WriteError(string? text)
    {
        if (Current.Value is { } capture) capture.Append(capture._error, text);
        else Console.Error.WriteLine(text);
    }

    private void Append(StringBuilder buffer, string? text)
    {
        // 未等待的后台任务也会继承 AsyncLocal。命令已返回时不能再写，也不能落到节点控制台。
        lock (_gate)
        {
            if (_closed) return;
            buffer.AppendLine(text);
        }
    }

    internal (string Output, string Error) Finish()
    {
        lock (_gate)
        {
            _closed = true;
            return (_output.ToString(), _error.ToString());
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
        }

        Current.Value = _previous;
    }
}
