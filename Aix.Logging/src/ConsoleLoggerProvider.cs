using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 按输出模板把日志同步写到标准输出。
// 注意：内置控制台不支持文件输出，指定文件路径会抛出异常。
internal sealed class ConsoleLoggerProvider : ILoggerProvider
{
    // 是否启用控制台输出。
    private readonly bool _enabled;
    // 控制台使用的日志格式。
    private readonly OutputTemplate _template;

    // 根据控制台开关和输出模板创建日志输出器。
    public ConsoleLoggerProvider(ILoggerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrEmpty(options.File.Path))
            throw new NotSupportedException(
                $"Built-in console logger does not support file output (file.path = \"{options.File.Path}\"). " +
                "Pass a file-capable logger provider to LoggerFactory.Config.");

        _enabled = options.Console;
        _template = OutputTemplate.Parse(options.Template);
    }

    // 为指定类别创建日志记录器，按当前模板将日志同步写到标准输出。
    public ILogger CreateLogger(string categoryName)
    {
        return new ConsoleLogger(categoryName, this);
    }

    // 结束控制台日志输出器的使用，不关闭进程的标准输出。
    public void Dispose()
    {
    }

    // 按模板格式化日志并写入标准输出。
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
        // 标准输出会同步每次写入，整条日志一次写完可避免其他线程的内容插入异常堆栈。
        Console.Out.Write(line);
    }

    // 把指定类别的日志交给控制台输出。
    private sealed class ConsoleLogger(string category, ConsoleLoggerProvider owner) : ILogger
    {
        // 判断是否接受指定级别的日志。这里只排除 None，不检查类别的最低级别。
        // 说明：控制台开关在实际写入时检查。
        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        // 内置控制台不支持日志作用域，返回 null。
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        // 按当前类别输出一条日志。
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            owner.Write(category, logLevel, state, exception, formatter);
        }
    }
}
