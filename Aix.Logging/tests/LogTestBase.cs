using System.Collections.Concurrent;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

// 各测试类共用 LoggerFactory 和 Console.Out，并行执行会互相改写配置和输出。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Logging.Tests;

// 提供可按测试需要调整的日志配置。
public sealed record TestOptions : ILoggerOptions
{
    public Dictionary<string, Level> Level { get; init; } = [];

    public bool Console { get; init; }

    public string Template { get; init; } = "{Message:l}{NewLine}";

    public FileOptions File { get; init; } = new();
}

// 保存一条日志及写入时生效的作用域属性。
internal sealed record CapturedLog(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception,
    IReadOnlyDictionary<string, object?> Scopes);

// 在内存中记录收到的日志、作用域和释放状态。
internal sealed class CapturingProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public bool Disposed { get; private set; }

    // 累计创建过的作用域数量，包括已结束的作用域。
    public int ScopeCount => _scopeCount;

    private int _scopeCount;

    // 返回按写入顺序排列的日志快照。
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
                // 从外到内合并，让内层作用域的同名属性优先。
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

// 每个测试结束后重置日志工厂，避免配置、级别和模板统计影响后续测试。
public abstract class LogTestBase : IDisposable
{
    public void Dispose()
    {
        LoggerFactory.Dispose();
    }
}

// 临时重定向进程的标准输出，以便检查控制台实际写出的文本。
internal static class ConsoleCapture
{
    // 执行指定操作并返回期间的标准输出，操作失败时也会恢复原来的输出。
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
