using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// 模板即身份的端到端行为：{MessageTemplate} scope 推送与渲染 + TemplateStats 按模板计数
public sealed class TemplateTests
{
    [Fact]
    public void 模板配了MessageTemplate_推入scope且互不串()
    {
        var provider = new CapturingProvider();
        var options = new TestOptions { Template = "[{MessageTemplate}|{MessageTemplate:l}] {Message:l}{NewLine}" };
        using (var factory = TestFactory.Create(options, _ => provider))
        {
            var logger = factory.CreateLogger("S");
            logger.Info("player {Id} entered", 1001);
            logger.Info("tick {Seq}", 7);
        }

        Assert.Equal(2, provider.ScopeCount);
        Assert.Equal("player {Id} entered", provider.Entries[0].Scopes["MessageTemplate"]);
        Assert.Equal("tick {Seq}", provider.Entries[1].Scopes["MessageTemplate"]);
    }

    [Fact]
    public void 模板没配MessageTemplate_不推scope但计数照样有()
    {
        var provider = new CapturingProvider();
        using var factory = TestFactory.Create(new TestOptions(), _ => provider);
        var logger = factory.CreateLogger("S");
        logger.Info("a");
        logger.Info("b {X}", 1);

        Assert.Equal(0, provider.ScopeCount);
        var stats = factory.TemplateStats();
        Assert.Equal(2, stats.Count);
        Assert.Equal(("a", 1L), stats.Single(pair => pair.Template == "a"));
        Assert.Equal(("b {X}", 1L), stats.Single(pair => pair.Template == "b {X}"));
    }

    [Fact]
    public void 计数_同模板累计_参数不同不影响_被级别拦下的不计()
    {
        var options = new TestOptions { Level = new Dictionary<string, Level> { ["default"] = Level.Warn } };
        using var factory = TestFactory.Create(options, _ => new CapturingProvider());
        var logger = factory.CreateLogger("S");
        logger.Info("hidden {X}", 1);
        for (var i = 0; i < 3; i++) logger.Warn("tick {Seq}", i);

        Assert.Equal(("tick {Seq}", 3L), Assert.Single(factory.TemplateStats()));
    }

    [Fact]
    public void 直写不经短名_也按模板计数()
    {
        using var factory = TestFactory.Create(new TestOptions(), _ => new CapturingProvider());
        var logger = factory.CreateLogger("S");
        logger.Log(LogLevel.Information, "direct write without the short names");
        logger.Info("via extension");

        Assert.Contains(("direct write without the short names", 1L), factory.TemplateStats());
        Assert.Equal(2, factory.TemplateStats().Count);
    }

    [Fact]
    public void 快照_多的在前_同数按模板串排()
    {
        using var factory = TestFactory.Create(new TestOptions(), _ => new CapturingProvider());
        var logger = factory.CreateLogger("S");
        logger.Info("beta");
        logger.Info("alpha");
        for (var i = 0; i < 3; i++) logger.Warn("warm {I}", i);

        var stats = factory.TemplateStats();
        Assert.Equal(("warm {I}", 3L), stats[0]);
        Assert.Equal(("alpha", 1L), stats[1]);
        Assert.Equal(("beta", 1L), stats[2]);
    }

    [Fact]
    public void 转义或写坏的MessageTemplate占位符_不误推scope()
    {
        foreach (var template in new[] { "{{MessageTemplate}} {Message:l}", "{MessageTemplate,} {Message:l}" })
        {
            var provider = new CapturingProvider();
            using var factory = TestFactory.Create(new TestOptions { Template = template }, _ => provider);
            factory.CreateLogger("S").Info("hi");
            Assert.Equal(0, provider.ScopeCount);
        }
    }
}
