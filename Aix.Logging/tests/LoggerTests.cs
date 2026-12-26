using Xunit;

namespace Aix.Logging.Tests;

public sealed class LoggerTests : LogTestBase
{
    [Fact]
    public void 未Config也能Create与写日志_默认控制台且默认Info()
    {
        var output = ConsoleCapture.Run(() =>
        {
            var logger = LoggerFactory.Create("Game.Lobby");
            logger.Debug("hidden debug");
            logger.Info("hello before config");
        });

        Assert.Matches(
            @"^\d{4}\.\d{4}\.\d{4}\.\d{5} \[INF\] Game\.Lobby: hello before config\r?\n$",
            output);
    }

    [Fact]
    public void 未Config也能调级别与查模板统计()
    {
        Assert.Equal(Level.Info, LoggerFactory.GetLevel("Game"));
        LoggerFactory.SetLevel("Game", Level.Debug);
        Assert.Equal(Level.Debug, LoggerFactory.GetLevel("Game"));

        var output = ConsoleCapture.Run(() => LoggerFactory.Create("Game").Debug("dbg {N}", 1));
        Assert.Contains("dbg 1", output);
        Assert.Equal(("dbg {N}", 1L), Assert.Single(LoggerFactory.TemplateStats()));

        LoggerFactory.ClearLevel("Game");
        Assert.Equal(Level.Info, LoggerFactory.GetLevel("Game"));
        LoggerFactory.SetLevel(Level.Warn);
        Assert.Equal(Level.Warn, LoggerFactory.GetLevel("Game"));
    }

    [Fact]
    public void 同一名字多次Create返回同一个对象_泛型重载用短类型名()
    {
        var first = LoggerFactory.Create("Game.Same");
        var second = LoggerFactory.Create("Game.Same");
        Assert.Same(first, second);
        Assert.Same(LoggerFactory.Create<LoggerTests>(), LoggerFactory.Create(nameof(LoggerTests)));
    }

    [Fact]
    public void Create传null_直接抛出()
    {
        // 故意绕过编译器的非空检查，验证运行时仍会拒绝空类别名。
        Assert.Throws<ArgumentNullException>(() => LoggerFactory.Create(null!));
    }
}
