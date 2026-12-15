using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// LogFactory 的生命周期规则：只许 Config 一次、失败后重试、释放后回到出厂默认、传进来的输出实例归工厂所有
public sealed class LogFactoryTests
{
    private static TestOptions NoOutput()
    {
        return new TestOptions();
    }

    [Fact]
    public void 未Config也能Create与写日志_默认控制台且默认Info()
    {
        using var factory = new LogFactory();
        var output = ConsoleCapture.Run(() =>
        {
            var logger = factory.CreateLogger("Game.Lobby");
            logger.Debug("hidden debug");
            logger.Info("hello before config");
        });

        Assert.Matches(
            @"^\d{4}\.\d{4}\.\d{4}\.\d{5} \[INF\] Game\.Lobby: hello before config\r?\n$",
            output);
    }

    [Fact]
    public void Config前拿到的Logger_Config后自动切换到新管道与新级别表()
    {
        using var factory = new LogFactory();
        var early = factory.CreateLogger("Early.Mod");
        var before = ConsoleCapture.Run(() => early.Info("from default"));
        Assert.Contains("Early.Mod: from default", before);

        var provider = new CapturingProvider();
        factory.Config(
            new TestOptions { Level = new Dictionary<string, Level> { ["Early"] = Level.Debug } },
            provider);

        // 同一只 ILogger 引用，无需重新 CreateLogger
        Assert.Same(early, factory.CreateLogger("Early.Mod"));
        early.Debug("after switch");

        var entry = Assert.Single(provider.Entries);
        Assert.Equal("Early.Mod", entry.Category);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal("after switch", entry.Message);
        Assert.Equal(("after switch", 1L), Assert.Single(factory.TemplateStats()));
    }

    [Fact]
    public void Config两次_第二次抛出_第一份不受影响()
    {
        using var factory = new LogFactory();
        var provider = new CapturingProvider();
        factory.Config(NoOutput(), provider);

        Assert.Throws<InvalidOperationException>(() => factory.Config(NoOutput(), new CapturingProvider()));
        factory.CreateLogger("Game").Info("still works");
        Assert.Equal(["still works"], provider.Messages);
    }

    [Fact]
    public void Config失败_原有管道不受影响_可以再Config()
    {
        using var factory = new LogFactory();
        Assert.Throws<ArgumentException>(() => factory.Config(new TestOptions { Template = "" }, new CapturingProvider()));

        var provider = new CapturingProvider();
        factory.Config(NoOutput(), provider);
        factory.CreateLogger("Game").Info("recovered");
        Assert.Equal(["recovered"], provider.Messages);
    }

    // 传进来的实例是调用方在 Config 之前建好的（可能已经开了文件、起了线程），Config 没接住就得替它释放
    [Fact]
    public void Config没接住的输出实例_当场释放()
    {
        using var factory = new LogFactory();

        // 配置不合法：管道没建起来
        var rejected = new CapturingProvider();
        Assert.Throws<ArgumentException>(() => factory.Config(new TestOptions { Template = "" }, rejected));
        Assert.True(rejected.Disposed);

        // 已经 Config 过：根本没去建管道。被拒的那份当场释放，已接住的那份不动
        var installed = new CapturingProvider();
        factory.Config(NoOutput(), installed);
        var spare = new CapturingProvider();
        Assert.Throws<InvalidOperationException>(() => factory.Config(NoOutput(), spare));
        Assert.True(spare.Disposed);
        Assert.False(installed.Disposed);
    }

    [Fact]
    public void Dispose之后_释放旧管道_已有Logger退回默认控制台_Config可以重来()
    {
        using var factory = new LogFactory();
        var first = new CapturingProvider();
        var second = new CapturingProvider();
        var logger = factory.CreateLogger("Game");

        factory.Config(NoOutput(), first);
        logger.Info("to first");
        Assert.Equal(["to first"], first.Messages);

        factory.Dispose();
        Assert.True(first.Disposed);

        // Dispose 后已有 logger 自动退回默认控制台
        var fallback = ConsoleCapture.Run(() => logger.Info("back to default"));
        Assert.Contains("Game: back to default", fallback);

        // Dispose 后带着新的输出实例再 Config
        factory.Config(NoOutput(), second);
        logger.Info("to second");
        Assert.Equal(["to second"], second.Messages);
    }

    [Fact]
    public void CreateLogger传null_直接抛出()
    {
        using var factory = new LogFactory();
        Assert.Throws<ArgumentNullException>(() => factory.CreateLogger(null!));
    }

    [Fact]
    public void 并发写日志同时反复Config与Dispose_不抛异常不失活()
    {
        using var factory = new LogFactory();
        var logger = factory.CreateLogger("Game.Race");

        using var done = new ManualResetEventSlim();
        Exception? failure = null;
        var writer = new Thread(() =>
        {
            try
            {
                while (!done.IsSet) logger.Info("tick");
            }
            catch (Exception e)
            {
                failure = e;
            }
        });

        ConsoleCapture.Run(() =>
        {
            writer.Start();
            for (var i = 0; i < 30; i++)
            {
                factory.Config(NoOutput(), new CapturingProvider());
                factory.Dispose();
            }

            done.Set();
            writer.Join();
        });

        Assert.Null(failure);
    }
}
