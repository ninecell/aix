using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// LogFactory 的生命周期规则：登记与配置的先后、只许一次、失败后重试、释放后回到出厂默认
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
            @"^\d{2}:\d{2}:\d{2}\.\d{3} \[INF\] Game\.Lobby: hello before config\r?\n$",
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
        factory.Register(_ => provider);
        factory.Config(new TestOptions
        {
            Level = new Dictionary<string, Level> { ["Early"] = Level.Debug }
        });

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
        factory.Register(_ => provider);
        factory.Config(NoOutput());

        Assert.Throws<InvalidOperationException>(() => factory.Config(NoOutput()));
        factory.CreateLogger("Game").Info("still works");
        Assert.Equal(["still works"], provider.Messages);
    }

    [Fact]
    public void Config失败_原有管道不受影响_可以再Config()
    {
        using var factory = new LogFactory();
        Assert.Throws<ArgumentException>(() => factory.Config(new TestOptions { Template = "" }));

        var provider = new CapturingProvider();
        factory.Register(_ => provider);
        factory.Config(NoOutput());
        factory.CreateLogger("Game").Info("recovered");
        Assert.Equal(["recovered"], provider.Messages);
    }

    [Fact]
    public void Dispose之后_释放旧管道_已有Logger退回默认控制台_Config可以重来()
    {
        using var factory = new LogFactory();
        var first = new CapturingProvider();
        var second = new CapturingProvider();
        var queue = new Queue<CapturingProvider>([first, second]);

        factory.Register(_ => queue.Dequeue());
        var logger = factory.CreateLogger("Game");

        factory.Config(NoOutput());
        logger.Info("to first");
        Assert.Equal(["to first"], first.Messages);

        factory.Dispose();
        Assert.True(first.Disposed);

        // Dispose 后已有 logger 自动退回默认控制台
        var fallback = ConsoleCapture.Run(() => logger.Info("back to default"));
        Assert.Contains("Game: back to default", fallback);

        // Dispose 保留已登记的工厂，再次 Config 依然调用它
        factory.Config(NoOutput());
        logger.Info("to second");
        Assert.Equal(["to second"], second.Messages);
    }

    [Fact]
    public void Register两次_第二次直接抛出()
    {
        using var factory = new LogFactory();
        factory.Register(_ => new CapturingProvider());
        var ex = Assert.Throws<InvalidOperationException>(() => factory.Register(_ => new CapturingProvider()));
        Assert.Contains("more than once", ex.Message);
    }

    [Fact]
    public void Config之后再Register_直接抛出()
    {
        using var factory = new LogFactory();
        factory.Config(NoOutput());
        var ex = Assert.Throws<InvalidOperationException>(() => factory.Register(_ => new CapturingProvider()));
        Assert.Contains("before Logger.Config", ex.Message);
    }

    [Fact]
    public void Config再Dispose之后再Register_仍然抛出()
    {
        using var factory = new LogFactory();
        factory.Config(NoOutput());
        factory.Dispose();
        var ex = Assert.Throws<InvalidOperationException>(() => factory.Register(_ => new CapturingProvider()));
        Assert.Contains("before Logger.Config", ex.Message);
    }

    [Fact]
    public void 工厂委托内重入Config或Register_直接抛出_原有管道不受影响()
    {
        using var reconfiguring = new LogFactory();
        reconfiguring.Register(_ =>
        {
            reconfiguring.Config(NoOutput());
            return new CapturingProvider();
        });

        var configEx = Assert.Throws<InvalidOperationException>(() => reconfiguring.Config(NoOutput()));
        Assert.Contains("more than once", configEx.Message);

        using var reregistering = new LogFactory();
        reregistering.Register(_ =>
        {
            reregistering.Register(_ => new CapturingProvider());
            return new CapturingProvider();
        });

        var registerEx = Assert.Throws<InvalidOperationException>(() => reregistering.Config(NoOutput()));
        Assert.Contains("more than once", registerEx.Message);

        var output = ConsoleCapture.Run(() => reconfiguring.CreateLogger("Game").Info("still default"));
        Assert.Contains("Game: still default", output);
    }

    [Fact]
    public void Register传null_直接抛出()
    {
        using var factory = new LogFactory();
        Assert.Throws<ArgumentNullException>(() => factory.Register(null!));
    }

    [Fact]
    public void CreateLogger传null_直接抛出()
    {
        using var factory = new LogFactory();
        Assert.Throws<ArgumentNullException>(() => factory.CreateLogger(null!));
    }

    [Fact]
    public void 工厂委托返回null_直接抛出_原有管道不受影响()
    {
        using var factory = new LogFactory();
        factory.Register(_ => null!);
        Assert.Throws<InvalidOperationException>(() => factory.Config(NoOutput()));

        // Config 失败未置位，默认控制台管道仍然可用
        var output = ConsoleCapture.Run(() => factory.CreateLogger("Game").Info("still default"));
        Assert.Contains("Game: still default", output);
    }

    [Fact]
    public void 并发写日志同时反复Config与Dispose_不抛异常不失活()
    {
        using var factory = new LogFactory();
        factory.Register(_ => new CapturingProvider());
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
                factory.Config(NoOutput());
                factory.Dispose();
            }

            done.Set();
            writer.Join();
        });

        Assert.Null(failure);
    }
}
