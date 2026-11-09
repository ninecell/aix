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

        logger.Debug("d");
        logger.Info("i");
        logger.Warn("w");
        logger.Error("e");

        Assert.Equal(new (LogLevel, string)[]
        {
            (LogLevel.Debug, "d"),
            (LogLevel.Information, "i"),
            (LogLevel.Warning, "w"),
            (LogLevel.Error, "e")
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
    public void 带三个参数_按位置填()
    {
        var logger = new CapturingLogger();

        logger.Info("{A} {B} {C}", 1, 2, 3);

        Assert.Equal("1 2 3", logger.Entries.Single().Message);
    }

    [Fact]
    public void 参数个数不限_超过三个照样填()
    {
        var logger = new CapturingLogger();

        logger.Info("{A} {B} {C} {D} {E}", 1, 2, 3, 4, 5);

        Assert.Equal("1 2 3 4 5", logger.Entries.Single().Message);
    }

    [Fact]
    public void 比洞多的参数_直接丢弃()
    {
        var logger = new CapturingLogger();

        logger.Info("one {One}", "v", "x1", "x2");

        Assert.Equal("one v", logger.Entries.Single().Message);
    }

    [Fact]
    public void 参数传null_等于没传_占位符按原文渲染()
    {
        var logger = new CapturingLogger();

        // 单个 null 会被 C# 当成整个参数数组传 null（不是装着 null 的数组），等于没传参数——
        // CS8625 警告提醒的就是这个，测试故意踩它
#pragma warning disable CS8625
        logger.Info("a {A} b", null);
#pragma warning restore CS8625

        Assert.Equal("a {A} b", logger.Entries.Single().Message);
    }

    [Fact]
    public void 异常重载_异常与消息都传下去()
    {
        var logger = new CapturingLogger();
        var boom = new InvalidOperationException("boom");

        logger.Warn(boom, "retry {Times}", 2);
        logger.Error(boom, "shutdown");

        Assert.Equal(LogLevel.Warning, logger.Entries[0].Level);
        Assert.Same(boom, logger.Entries[0].Exception);
        Assert.Equal("retry 2", logger.Entries[0].Message);
        Assert.Equal(LogLevel.Error, logger.Entries[1].Level);
        Assert.Same(boom, logger.Entries[1].Exception);
        Assert.Equal("shutdown", logger.Entries[1].Message);
    }

    [Fact]
    public void 级别没开_不会进到日志()
    {
        var logger = new CapturingLogger { EnabledFrom = LogLevel.Warning };

        logger.Debug("d");
        logger.Info("i");
        logger.Info("i {Any}", 1);
        Assert.Empty(logger.Entries);

        logger.Warn("w");
        Assert.Single(logger.Entries);
    }
}
