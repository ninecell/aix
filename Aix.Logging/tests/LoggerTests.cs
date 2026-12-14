using Xunit;

namespace Aix.Logging.Tests;

// 进程级静态门面的薄包装验证（不向静态门面 Register/Config，避免污染单槽登记状态）；
// 登记、配置切换、重入报错与释放规则都在 LogFactoryTests 用独立实例逐条验证。
public sealed class LoggerTests
{
    [Fact]
    public void 未Config也能Create与写日志_默认控制台且默认Info()
    {
        try
        {
            var output = ConsoleCapture.Run(() =>
            {
                var logger = Logger.Create("Game.Lobby");
                logger.Debug("hidden debug");
                logger.Info("hello before config");
            });

            Assert.Matches(
                @"^\d{2}:\d{2}:\d{2}\.\d{3} \[INF\] Game\.Lobby: hello before config\r?\n$",
                output);
        }
        finally
        {
            Logger.Dispose();
        }
    }

    [Fact]
    public void 未Config也能调级别与查模板统计()
    {
        try
        {
            Assert.Equal(Level.Info, Logger.GetLevel("Game"));
            Logger.SetLevel("Game", Level.Debug);
            Assert.Equal(Level.Debug, Logger.GetLevel("Game"));

            var output = ConsoleCapture.Run(() => Logger.Create("Game").Debug("dbg {N}", 1));
            Assert.Contains("dbg 1", output);
            Assert.Equal(("dbg {N}", 1L), Assert.Single(Logger.TemplateStats()));

            Logger.ClearLevel("Game");
            Assert.Equal(Level.Info, Logger.GetLevel("Game"));
            Logger.SetLevel(Level.Warn);
            Assert.Equal(Level.Warn, Logger.GetLevel("Game"));
        }
        finally
        {
            Logger.Dispose();
        }
    }

    [Fact]
    public void 同一名字多次Create返回同一个对象_泛型重载用短类型名()
    {
        var first = Logger.Create("Game.Same");
        var second = Logger.Create("Game.Same");
        Assert.Same(first, second);
        Assert.Same(Logger.Create<LoggerTests>(), Logger.Create(nameof(LoggerTests)));
    }

    [Fact]
    public void Register传null_直接抛出()
    {
        Assert.Throws<ArgumentNullException>(() => Logger.Register(null!));
    }

    [Fact]
    public void Create传null_直接抛出()
    {
        Assert.Throws<ArgumentNullException>(() => Logger.Create(null!));
    }
}
