using System.Collections.Concurrent;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

// Logger 门面和 Console.Out 都是进程级共享状态，关闭并行防止不同测试类互相串扰
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Logging.Tests;

// ILoggerOptions 的测试桩：库不替调用方持有配置默认值，测试按需造数
public sealed record TestOptions : ILoggerOptions
{
    public Dictionary<string, Level> Level { get; init; } = [];

    public bool Console { get; init; }

    public string Template { get; init; } = "{Message:l}{NewLine}";

    public FileOptions File { get; init; } = new();
}

internal sealed record CapturedLog(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception,
    IReadOnlyDictionary<string, object?> Scopes);

// 内存捕获实现：零磁盘 IO，精确记录经 GatedLogger 放行的日志、scope 和 Dispose 状态
internal sealed class CapturingProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public bool Disposed { get; private set; }

    public int ScopeCount => _scopeCount;

    private int _scopeCount;

    public IReadOnlyList<CapturedLog> Entries => _entries.ToArray();

    public string[] Messages => _entries.Select(e => e.Message).ToArray();

    public ILogger CreateLogger(string categoryName)
    {
        return new CapturingLogger(categoryName, this);
    }

    public void Dispose()
    {
        Disposed = true;
    }

    private sealed class CapturingLogger(string category, CapturingProvider owner) : ILogger
    {
        private readonly AsyncLocal<Stack<object>?> _scopes = new();

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            Interlocked.Increment(ref owner._scopeCount);
            var stack = _scopes.Value ??= new Stack<object>();
            stack.Push(state);
            return new ScopePop(stack);
        }

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var merged = new Dictionary<string, object?>();
            if (_scopes.Value is { Count: > 0 } stack)
                foreach (var item in stack.Reverse())
                    if (item is IEnumerable<KeyValuePair<string, object>> pairs)
                        foreach (var (k, v) in pairs)
                            merged[k] = v;

            owner._entries.Enqueue(new CapturedLog(category, logLevel, formatter(state, exception), exception, merged));
        }

        private sealed class ScopePop(Stack<object> stack) : IDisposable
        {
            public void Dispose()
            {
                if (stack.Count > 0) stack.Pop();
            }
        }
    }
}

internal static class TestFactory
{
    public static LogFactory Create(ILoggerOptions options, Func<ILoggerOptions, ILoggerProvider>? provider = null)
    {
        var factory = new LogFactory();
        if (provider is not null) factory.Register(provider);
        factory.Config(options);
        return factory;
    }
}

internal static class ConsoleCapture
{
    public static string Run(Action action)
    {
        var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(TextWriter.Synchronized(output));
        try
        {
            action();
        }
        finally
        {
            Console.SetOut(original);
        }

        return output.ToString();
    }
}
