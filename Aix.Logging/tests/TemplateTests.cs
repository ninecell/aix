using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// 模板即身份的端到端行为：{MessageTemplate} scope 推送与渲染 + TemplateStats 按模板计数
public sealed class TemplateTests : LogTestBase
{
    [Fact]
    public void 模板配了MessageTemplate_推入scope且互不串()
    {
        var provider = new CapturingProvider();
        var options = new TestOptions { Template = "[{MessageTemplate}|{MessageTemplate:l}] {Message:l}{NewLine}" };
        LoggerFactory.Config(options, provider);
        var logger = LoggerFactory.Create("S");
        logger.Info("player {Id} entered", 1001);
        logger.Info("tick {Seq}", 7);

        Assert.Equal(2, provider.ScopeCount);
        Assert.Equal("player {Id} entered", provider.Entries[0].Scopes["MessageTemplate"]);
        Assert.Equal("tick {Seq}", provider.Entries[1].Scopes["MessageTemplate"]);
    }

    [Fact]
    public void 模板没配MessageTemplate_不推scope但计数照样有()
    {
        var provider = new CapturingProvider();
        LoggerFactory.Config(new TestOptions(), provider);
        var logger = LoggerFactory.Create("S");
        logger.Info("a");
        logger.Info("b {X}", 1);

        Assert.Equal(0, provider.ScopeCount);
        var stats = LoggerFactory.TemplateStats();
        Assert.Equal(2, stats.Count);
        Assert.Equal(("a", 1L), stats.Single(pair => pair.Template == "a"));
        Assert.Equal(("b {X}", 1L), stats.Single(pair => pair.Template == "b {X}"));
    }

    [Fact]
    public void 计数_同模板累计_参数不同不影响_被级别拦下的不计()
    {
        var options = new TestOptions { Level = new Dictionary<string, Level> { ["default"] = Level.Warn } };
        LoggerFactory.Config(options, new CapturingProvider());
        var logger = LoggerFactory.Create("S");
        logger.Info("hidden {X}", 1);
        for (var i = 0; i < 3; i++) logger.Warn("tick {Seq}", i);

        Assert.Equal(("tick {Seq}", 3L), Assert.Single(LoggerFactory.TemplateStats()));
    }

    [Fact]
    public void 直写不经短名_也按模板计数()
    {
        LoggerFactory.Config(new TestOptions(), new CapturingProvider());
        var logger = LoggerFactory.Create("S");
        logger.Log(LogLevel.Information, "direct write without the short names");
        logger.Info("via extension");

        Assert.Contains(("direct write without the short names", 1L), LoggerFactory.TemplateStats());
        Assert.Equal(2, LoggerFactory.TemplateStats().Count);
    }

    [Fact]
    public void 快照_多的在前_同数按模板串排()
    {
        LoggerFactory.Config(new TestOptions(), new CapturingProvider());
        var logger = LoggerFactory.Create("S");
        logger.Info("beta");
        logger.Info("alpha");
        for (var i = 0; i < 3; i++) logger.Warn("warm {I}", i);

        var stats = LoggerFactory.TemplateStats();
        Assert.Equal(("warm {I}", 3L), stats[0]);
        Assert.Equal(("alpha", 1L), stats[1]);
        Assert.Equal(("beta", 1L), stats[2]);
    }

    [Theory]
    [InlineData("{{MessageTemplate}} {Message:l}")]
    [InlineData("{MessageTemplate,} {Message:l}")]
    [InlineData("{MessageTemplate,:l} {Message:l}")]
    public void 转义或写坏的MessageTemplate占位符_不误推scope(string template)
    {
        var provider = new CapturingProvider();
        LoggerFactory.Config(new TestOptions { Template = template }, provider);
        LoggerFactory.Create("S").Info("hi");
        Assert.Equal(0, provider.ScopeCount);
    }
}
