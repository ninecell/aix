using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

// 模板即身份的端到端行为：{MessageTemplate} 随行渲染 + TemplateStats 按模板计数
public sealed class TemplateTests : LogTestBase
{
    [Fact]
    public void 模板配了MessageTemplate_模板原文随行输出()
    {
        // 同一输出模板里带 :l 后缀和不带各写一次，两种写都要渲染出来；两行不同模板也互不串
        var lines = WriteAndRead("[{MessageTemplate}|{MessageTemplate:l}] {Message:l}{NewLine}", logger =>
        {
            logger.Info("player {Id} entered", 1001);
            logger.Info("tick {Seq}", 7);
        });

        Assert.Equal("[player {Id} entered|player {Id} entered] player 1001 entered", lines[0]);
        Assert.Equal("[tick {Seq}|tick {Seq}] tick 7", lines[1]);
    }

    [Fact]
    public void 模板没配MessageTemplate_计数照样有()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            var logger = factory.CreateLogger("S");
            logger.Info("a");
            logger.Info("b {X}", 1);

            var stats = factory.TemplateStats();
            Assert.Equal(2, stats.Count);
            Assert.Equal(("a", 1L), stats.Single(pair => pair.Template == "a"));
            Assert.Equal(("b {X}", 1L), stats.Single(pair => pair.Template == "b {X}"));
        }
    }

    [Fact]
    public void 计数_同模板累计_参数不同不影响_被级别拦下的不计()
    {
        var options = FileOnly();
        options.Level["default"] = Level.Warn;
        using (var factory = new LogFactory(options))
        {
            var logger = factory.CreateLogger("S");
            logger.Info("hidden {X}", 1);
            for (var i = 0; i < 3; i++) logger.Warn("tick {Seq}", i);

            Assert.Equal(("tick {Seq}", 3L), Assert.Single(factory.TemplateStats()));
        }
    }

    [Fact]
    public void 直写不经短名_也按模板计数()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            var logger = (ILogger)factory.CreateLogger("S");
            logger.Log(LogLevel.Information, "direct write without the short names");
            logger.Info("via extension");

            Assert.Contains(("direct write without the short names", 1L), factory.TemplateStats());
            Assert.Equal(2, factory.TemplateStats().Count);
        }
    }

    [Fact]
    public void 快照_多的在前_同数按模板串排()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            var logger = factory.CreateLogger("S");
            logger.Info("beta");
            logger.Info("alpha");
            for (var i = 0; i < 3; i++) logger.Warn("warm {I}", i);

            var stats = factory.TemplateStats();
            Assert.Equal(("warm {I}", 3L), stats[0]);
            Assert.Equal(("alpha", 1L), stats[1]);
            Assert.Equal(("beta", 1L), stats[2]);
        }
    }

    // 写完落盘再读出正文（跳过框架自己写的启动行）
    private string[] WriteAndRead(string template, Action<ILogger> write)
    {
        using (var factory = new LogFactory(FileOnly(template)))
        {
            write(factory.CreateLogger("S"));
        }

        return RawLines().Skip(1).ToArray();
    }
}
