using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 内置控制台日志实现：同步按 options.Template 写到标准输出，零外部依赖。
// 未通过 Logger.Register 注册外部实现时，Logger 默认使用它；不负责写文件，配了 file.path 直接拒绝。
internal sealed class ConsoleLoggerProvider : ILoggerProvider
{
    private readonly bool _enabled;
    private readonly OutputTemplate _template;

    public ConsoleLoggerProvider(ILoggerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrEmpty(options.File.Path))
            throw new NotSupportedException(
                $"Built-in console logger does not support file output (file.path = \"{options.File.Path}\"). " +
                "Register a file-capable logger provider before Logger.Config.");

        _enabled = options.Console;
        _template = OutputTemplate.Parse(options.Template);
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new ConsoleLogger(categoryName, this);
    }

    public void Dispose()
    {
        // 标准输出归进程所有，不在这里关闭
    }

    private void Write<TState>(
        string category,
        LogLevel logLevel,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!_enabled) return;

        var entry = new LogEntry<TState>(category, logLevel, state, exception, formatter, DateTimeOffset.Now);
        var line = _template.Render(in entry);
        // 整行（含异常堆栈）拼成一次 Write 调用；.NET 的 Console.Out 经过 TextWriter.Synchronized 包装，单次 Write 原子不交错
        Console.Out.Write(line);
    }

    private sealed class ConsoleLogger(string category, ConsoleLoggerProvider owner) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            owner.Write(category, logLevel, state, exception, formatter);
        }
    }
}
