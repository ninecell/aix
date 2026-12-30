using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LogPipelineTests : LogTestBase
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

        LoggerFactory.Config(options, provider);
        Write("App", Level.Debug);
        Write("App", Level.Info);
        Write("Noisy.Sub", Level.Info);
        Write("Noisy.Sub", Level.Warn);
        Write("Noisy.Detail.Inner", Level.Debug);
        Write("NoisyNeighbor", Level.Info);
        Write("Muted", Level.Fatal);

        Assert.Equal(
            new[] { "App Info", "Noisy.Sub Warn", "Noisy.Detail.Inner Debug", "NoisyNeighbor Info" },
            provider.Messages);

        static void Write(string category, Level level)
        {
            LoggerFactory.Create(category).Log((LogLevel)level, "{Category} {Severity}", category, level);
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
        // 故意绕过非空检查，验证缺少级别表或文件选项时会拒绝配置。
        Assert.Throws<ArgumentException>(() =>
            LoggerFactory.Config(new TestOptions { Level = null! }, new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            LoggerFactory.Config(new TestOptions { File = null! }, new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            LoggerFactory.Config(new TestOptions { File = new FileOptions { MaxSizeMB = 0 } }, new CapturingProvider()));
        Assert.Throws<ArgumentException>(() =>
            LoggerFactory.Config(new TestOptions { File = new FileOptions { RetainDays = 0 } }, new CapturingProvider()));
    }

    [Fact]
    public void 模板留空或全是空白_直接抛出_不替默认格式兜底()
    {
        // 显式指定空白模板属于配置错误，不能当作未指定模板。
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = "" }));
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = "   " }));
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
            Assert.Throws<ArgumentException>(() => LoggerFactory.Config(new TestOptions { Template = template }));

        LoggerFactory.Config(new TestOptions { Template = "{Message,-20}{NewLine}" });
        LoggerFactory.Dispose();
        LoggerFactory.Config(new TestOptions { Template = "{Message,10:l}{NewLine}" });
    }

    [Fact]
    public void 级别表空_没写default键_默认级别按Info兜底()
    {
        LoggerFactory.Config(new TestOptions());
        Assert.Equal(Level.Info, LoggerFactory.GetLevel("anybody"));
    }

    [Fact]
    public void 控制台输出_按行格式写到标准输出()
    {
        var output = ConsoleCapture.Run(() =>
        {
            LoggerFactory.Config(
                new TestOptions { Console = true, Template = "[{Level:u3}] {SourceContext}: {Message:l}{NewLine}" });
            LoggerFactory.Create("Game.Lobby").Info("hello console");
        });

        Assert.Matches(@"^\[INF\] Game\.Lobby: hello console\r?\n$", output);
    }
}
