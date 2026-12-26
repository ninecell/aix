using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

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

    [Fact]
    public void Config没接住的输出实例_当场释放()
    {
        // 传入的输出实例可能已经打开文件，即使配置无效也需要释放。
        var rejected = new CapturingProvider();
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = "" }, rejected));
        Assert.True(rejected.Disposed);

        // 重复配置失败时，仍在使用的输出实例不能被一起释放。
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

        var fallback = ConsoleCapture.Run(() => logger.Info("back to default"));
        Assert.Contains("Game: back to default", fallback);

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
