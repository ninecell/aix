using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// LoggerFactory 的生命周期规则：只许 Config 一次、失败后重试、释放后回到出厂默认、传进来的输出实例归工厂所有
public sealed class FactoryTests : LogTestBase
{
    [Fact]
    public void Dispose后_同名Logger仍复用_级别和模板统计恢复默认()
    {
        LoggerFactory.Config(new TestOptions(), new CapturingProvider());
        var logger = LoggerFactory.Create("Game");
        LoggerFactory.SetLevel("Game", Level.Debug);
        logger.Debug("before dispose");
        Assert.Single(LoggerFactory.TemplateStats());

        LoggerFactory.Dispose();

        Assert.Same(logger, LoggerFactory.Create("Game"));
        Assert.False(logger.IsEnabled(LogLevel.Debug));
        Assert.Equal(Level.Info, LoggerFactory.GetLevel("Game"));
        Assert.Empty(LoggerFactory.TemplateStats());
    }

    [Fact]
    public void Config前拿到的Logger_Config后自动切换到新管道与新级别表()
    {
        var early = LoggerFactory.Create("Early.Mod");
        var before = ConsoleCapture.Run(() => early.Info("from default"));
        Assert.Contains("Early.Mod: from default", before);

        var provider = new CapturingProvider();
        LoggerFactory.Config(
            new TestOptions { Level = new Dictionary<string, Level> { ["Early"] = Level.Debug } },
            provider);

        // 同一只 ILogger 引用，无需重新 Create
        Assert.Same(early, LoggerFactory.Create("Early.Mod"));
        early.Debug("after switch");

        var entry = Assert.Single(provider.Entries);
        Assert.Equal("Early.Mod", entry.Category);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal("after switch", entry.Message);
        Assert.Equal(("after switch", 1L), Assert.Single(LoggerFactory.TemplateStats()));
    }

    [Fact]
    public void Config两次_第二次抛出_第一份不受影响()
    {
        var provider = new CapturingProvider();
        LoggerFactory.Config(new TestOptions(), provider);

        Assert.Throws<InvalidOperationException>(() => LoggerFactory.Config(new TestOptions(), new CapturingProvider()));
        LoggerFactory.Create("Game").Info("still works");
        Assert.Equal(["still works"], provider.Messages);
    }

    [Fact]
    public void Config失败_原有管道不受影响_可以再Config()
    {
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = "" }, new CapturingProvider()));

        var provider = new CapturingProvider();
        LoggerFactory.Config(new TestOptions(), provider);
        LoggerFactory.Create("Game").Info("recovered");
        Assert.Equal(["recovered"], provider.Messages);
    }

    // 传进来的实例是调用方在 Config 之前建好的（可能已经开了文件、起了线程），Config 没接住就得替它释放
    [Fact]
    public void Config没接住的输出实例_当场释放()
    {
        // 配置不合法：管道没建起来
        var rejected = new CapturingProvider();
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = "" }, rejected));
        Assert.True(rejected.Disposed);

        // 已经 Config 过：根本没去建管道。被拒的那份当场释放，已接住的那份不动
        var installed = new CapturingProvider();
        LoggerFactory.Config(new TestOptions(), installed);
        var spare = new CapturingProvider();
        Assert.Throws<InvalidOperationException>(() => LoggerFactory.Config(new TestOptions(), spare));
        Assert.True(spare.Disposed);
        Assert.False(installed.Disposed);
    }

    [Fact]
    public void Dispose之后_释放旧管道_已有Logger退回默认控制台_Config可以重来()
    {
        var first = new CapturingProvider();
        var second = new CapturingProvider();
        var logger = LoggerFactory.Create("Game");

        LoggerFactory.Config(new TestOptions(), first);
        logger.Info("to first");
        Assert.Equal(["to first"], first.Messages);

        LoggerFactory.Dispose();
        Assert.True(first.Disposed);

        // Dispose 后已有 logger 自动退回默认控制台
        var fallback = ConsoleCapture.Run(() => logger.Info("back to default"));
        Assert.Contains("Game: back to default", fallback);

        // Dispose 后带着新的输出实例再 Config
        LoggerFactory.Config(new TestOptions(), second);
        logger.Info("to second");
        Assert.Equal(["to second"], second.Messages);
    }

    [Fact]
    public void 并发写日志同时反复Config与Dispose_不抛异常不失活()
    {
        var logger = LoggerFactory.Create("Game.Race");

        using var started = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        Exception? failure = null;
        var writer = new Thread(() =>
        {
            try
            {
                logger.Info("first");
                started.Set();
                while (!done.IsSet) logger.Info("tick");
            }
            catch (Exception e)
            {
                failure = e;
                started.Set();
            }
        });

        ConsoleCapture.Run(() =>
        {
            writer.Start();
            try
            {
                // 等写线程真正写过一条日志，避免切换全部结束后它才开始运行。
                Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
                for (var i = 0; i < 30; i++)
                {
                    LoggerFactory.Config(new TestOptions(), new CapturingProvider());
                    LoggerFactory.Dispose();
                }
            }
            finally
            {
                done.Set();
                writer.Join();
            }
        });

        Assert.Null(failure);
    }
}
