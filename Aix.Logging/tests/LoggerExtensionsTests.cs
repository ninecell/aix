using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LoggerExtensionsTests
{
    // 记下每次真正进到 ILogger.Log 的级别、渲染后的消息与异常
    private sealed class CapturingLogger : ILogger
    {
        public LogLevel EnabledFrom { get; set; } = LogLevel.Trace;
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel >= EnabledFrom;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }

    [Fact]
    public void 短名写出的级别_与内置长名一致()
    {
        var logger = new CapturingLogger();

        logger.Trace("t");
        logger.Debug("d");
        logger.Info("i");
        logger.Warn("w");
        logger.Error("e");
        logger.Fatal("f");

        Assert.Equal(new (LogLevel, string)[]
        {
            (LogLevel.Trace, "t"),
            (LogLevel.Debug, "d"),
            (LogLevel.Information, "i"),
            (LogLevel.Warning, "w"),
            (LogLevel.Error, "e"),
            (LogLevel.Critical, "f")
        }, logger.Entries.Select(e => (e.Level, e.Message)).ToArray());
    }

    [Fact]
    public void 带参数_消息模板按参数渲染()
    {
        var logger = new CapturingLogger();

        logger.Info("actor {Id} tick {Count}", 42, 3);

        var (level, message, exception) = logger.Entries.Single();
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal("actor 42 tick 3", message);
        Assert.Null(exception);
    }

    [Fact]
    public void 异常重载_异常与消息都传下去()
    {
        var logger = new CapturingLogger();
        var boom = new InvalidOperationException("boom");

        logger.Warn(boom, "retry {Times}", 2);
        logger.Fatal(boom, "shutdown");

        Assert.Equal(LogLevel.Warning, logger.Entries[0].Level);
        Assert.Same(boom, logger.Entries[0].Exception);
        Assert.Equal("retry 2", logger.Entries[0].Message);
        Assert.Equal(LogLevel.Critical, logger.Entries[1].Level);
        Assert.Same(boom, logger.Entries[1].Exception);
        Assert.Equal("shutdown", logger.Entries[1].Message);
    }

    [Fact]
    public void 级别没开_不会进到日志()
    {
        var logger = new CapturingLogger { EnabledFrom = LogLevel.Warning };

        logger.Trace("t");
        logger.Debug("d");
        logger.Info("i");
        logger.Info("i {Any}", 1);
        Assert.Empty(logger.Entries);

        logger.Warn("w");
        Assert.Single(logger.Entries);
    }
}
