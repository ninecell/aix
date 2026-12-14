using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// 按配置建管道：级别表怎么读、配置不合法时拦下、内置控制台输出
public sealed class LogPipelineTests
{
    [Fact]
    public void 级别_按类别前缀单独指定_只在点号处匹配_最长的生效()
    {
        var provider = new CapturingProvider();
        var options = new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Info,
                ["Noisy"] = Level.Warn,
                ["Noisy.Detail"] = Level.Debug,
                ["Muted"] = Level.None
            }
        };

        using (var factory = TestFactory.Create(options, _ => provider))
        {
            Write(factory, "App", Level.Debug);
            Write(factory, "App", Level.Info);
            Write(factory, "Noisy.Sub", Level.Info);
            Write(factory, "Noisy.Sub", Level.Warn);
            Write(factory, "Noisy.Detail.Inner", Level.Debug);
            Write(factory, "NoisyNeighbor", Level.Info);
            Write(factory, "Muted", Level.Fatal);
        }

        Assert.Equal(
            new[] { "App Info", "Noisy.Sub Warn", "Noisy.Detail.Inner Debug", "NoisyNeighbor Info" },
            provider.Messages);

        static void Write(LogFactory factory, string category, Level level)
        {
            factory.CreateLogger(category).Log((LogLevel)level, "{Category} {Severity}", category, level);
        }
    }

    [Fact]
    public void Level枚举_与LogLevel数字逐个对齐_强转即互译()
    {
        Assert.Equal((int)LogLevel.Trace, (int)Level.Trace);
        Assert.Equal((int)LogLevel.Debug, (int)Level.Debug);
        Assert.Equal((int)LogLevel.Information, (int)Level.Info);
        Assert.Equal((int)LogLevel.Warning, (int)Level.Warn);
        Assert.Equal((int)LogLevel.Error, (int)Level.Error);
        Assert.Equal((int)LogLevel.Critical, (int)Level.Fatal);
        Assert.Equal((int)LogLevel.None, (int)Level.None);
    }

    [Fact]
    public void 创建_配置值不合法时抛出()
    {
        Assert.Throws<ArgumentException>(() =>
            TestFactory.Create(new TestOptions { Level = null! }, _ => new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            TestFactory.Create(new TestOptions { File = null! }, _ => new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            TestFactory.Create(new TestOptions { File = new FileOptions { MaxSizeMB = 0 } }, _ => new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            TestFactory.Create(new TestOptions { File = new FileOptions { RetainDays = 0 } }, _ => new CapturingProvider()));
    }

    [Fact]
    public void 模板留空或全是空白_直接抛出_不替默认格式兜底()
    {
        // 默认值归调用方管；留空说明配置写错了，要默认格式就把 template 这行删掉
        Assert.Throws<ArgumentException>(() => TestFactory.Create(new TestOptions { Template = "" }));
        Assert.Throws<ArgumentException>(() => TestFactory.Create(new TestOptions { Template = "   " }));
    }

    [Fact]
    public void 创建_模板里没有消息字段时抛出_带格式或对齐宽度放行()
    {
        string[] invalid =
        [
            "only {Level:u3} here{NewLine}",
            "{MessageTemplate}{NewLine}",
            "{message}",
            "{{Message}}{NewLine}",
            "{Message:l",
            "{Message,}{NewLine}",
            "{Message,:l}{NewLine}",
            "{Message,abc}{NewLine}",
            "{Message,+10}{NewLine}"
        ];
        foreach (var template in invalid)
            Assert.Throws<ArgumentException>(() => TestFactory.Create(new TestOptions { Template = template }));

        using var aligned = TestFactory.Create(new TestOptions { Template = "{Message,-20}{NewLine}" });
        using var alignedWithFormat = TestFactory.Create(new TestOptions { Template = "{Message,10:l}{NewLine}" });
    }

    [Fact]
    public void 级别表空_没写default键_默认级别按Info兜底()
    {
        using var factory = TestFactory.Create(new TestOptions());
        Assert.Equal(Level.Info, factory.GetLevel("anybody"));
    }

    [Fact]
    public void 控制台输出_按行格式写到标准输出()
    {
        var output = ConsoleCapture.Run(() =>
        {
            using var factory = TestFactory.Create(
                new TestOptions { Console = true, Template = "[{Level:u3}] {SourceContext}: {Message:l}{NewLine}" });
            factory.CreateLogger("Game.Lobby").Info("hello console");
        });

        Assert.Matches(@"^\[INF\] Game\.Lobby: hello console\r?\n$", output);
    }
}
