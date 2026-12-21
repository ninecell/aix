using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LevelControlTests : LogTestBase
{
    private static CapturingProvider Configure(TestOptions? options = null)
    {
        var provider = new CapturingProvider();
        LoggerFactory.Config(options ?? new TestOptions(), provider);
        return provider;
    }

    [Fact]
    public void 运行时调级别_同一个logger对象立即生效()
    {
        var provider = Configure();
        var logger = LoggerFactory.Create("Game");
        logger.Info("info 1");
        logger.Debug("dbg 1");
        LoggerFactory.SetLevel("Game", Level.Debug);
        logger.Debug("dbg 2");
        LoggerFactory.ClearLevel("Game");
        logger.Debug("dbg 3");

        Assert.Equal(new[] { "info 1", "dbg 2" }, provider.Messages);
    }

    [Fact]
    public void 条目按前缀作用_只影响目标()
    {
        var provider = Configure();
        LoggerFactory.SetLevel("Game", Level.Trace);
        LoggerFactory.Create("Game.Room").Log(LogLevel.Trace, "room trace");
        LoggerFactory.Create("Other").Log(LogLevel.Trace, "other trace");

        Assert.Equal(new[] { "room trace" }, provider.Messages);
    }

    [Fact]
    public void 实例条目只影响该实例_不影响兄弟实例()
    {
        var provider = Configure();
        var room5 = LoggerFactory.Create("Game.Room.room-5");
        var room6 = LoggerFactory.Create("Game.Room.room-6");
        LoggerFactory.SetLevel("Game.Room.room-5", Level.Trace);
        room5.Log(LogLevel.Trace, "five");
        room6.Log(LogLevel.Trace, "six");

        Assert.Equal(new[] { "five" }, provider.Messages);
    }

    [Fact]
    public void 运行时条目与配置条目同台竞争_最长的赢()
    {
        var provider = Configure(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Error,
                ["Game.Room"] = Level.Warn
            }
        });

        LoggerFactory.SetLevel("Game", Level.Trace);
        var logger = LoggerFactory.Create("Game.Room.x");
        logger.Log(LogLevel.Trace, "t1");
        logger.Warn("w1");
        LoggerFactory.SetLevel("Game.Room", Level.Trace);
        logger.Log(LogLevel.Trace, "t2");
        LoggerFactory.ClearLevel("Game.Room");
        logger.Log(LogLevel.Trace, "t3");

        // t1 不写：配置的 Game.Room=warn 比运行时的 Game=trace 更长，赢；t3 不写：运行时条目删掉，露回配置的 warn
        Assert.Equal(new[] { "w1", "t2" }, provider.Messages);
    }

    [Fact]
    public void 调默认级别_影响所有没有条目的类别()
    {
        var provider = Configure();
        LoggerFactory.SetLevel(Level.Trace);
        LoggerFactory.Create("A").Log(LogLevel.Trace, "a");
        LoggerFactory.SetLevel(Level.Error);
        LoggerFactory.Create("B").Warn("b");

        Assert.Equal(new[] { "a" }, provider.Messages);
    }

    [Fact]
    public void 不走短名直接调Log也被闸门拦住()
    {
        var provider = Configure();
        var logger = LoggerFactory.Create("Raw");
        logger.Log(LogLevel.Debug, "raw 1");
        LoggerFactory.SetLevel("Raw", Level.Debug);
        logger.Log(LogLevel.Debug, "raw 2");

        Assert.Equal(new[] { "raw 2" }, provider.Messages);
    }

    [Fact]
    public void GetLevel_给出名字当前生效的级别()
    {
        Configure(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Info,
                ["Game"] = Level.Warn
            }
        });

        Assert.Equal(Level.Warn, LoggerFactory.GetLevel("Game.Room.5"));
        LoggerFactory.SetLevel("Game.Room.5", Level.Trace);
        Assert.Equal(Level.Trace, LoggerFactory.GetLevel("Game.Room.5"));
        Assert.Equal(Level.Warn, LoggerFactory.GetLevel("Game.Other"));
        LoggerFactory.ClearLevel("Game.Room.5");
        Assert.Equal(Level.Warn, LoggerFactory.GetLevel("Game.Room.5"));
    }

    [Fact]
    public void 名字空白_调级别和查级别都直接抛出()
    {
        Configure();
        Assert.Throws<ArgumentException>(() => LoggerFactory.SetLevel(" ", Level.Debug));
        Assert.Throws<ArgumentException>(() => LoggerFactory.ClearLevel(""));
        Assert.Throws<ArgumentException>(() => LoggerFactory.GetLevel(" "));
    }

    [Fact]
    public void 类别名不分大小写_配置与运行时条目都认()
    {
        Configure(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["DEFAULT"] = Level.Warn,
                ["game"] = Level.Debug
            }
        });

        Assert.Equal(Level.Warn, LoggerFactory.GetLevel("Other"));
        Assert.Equal(Level.Debug, LoggerFactory.GetLevel("Game.Lobby"));
        LoggerFactory.SetLevel("GAME.ROOM", Level.Trace);
        Assert.Equal(Level.Trace, LoggerFactory.GetLevel("Game.Room.room-5"));
        LoggerFactory.ClearLevel("game.room");
        Assert.Equal(Level.Debug, LoggerFactory.GetLevel("Game.Room.room-5"));
    }

    [Fact]
    public void 默认级别不能是None_配置和运行时都直接抛出()
    {
        var bad = new TestOptions { Level = new Dictionary<string, Level> { ["default"] = Level.None } };
        Assert.Throws<ArgumentException>(() => LoggerFactory.Config(bad, new CapturingProvider()));

        Configure();
        Assert.Throws<ArgumentException>(() => LoggerFactory.SetLevel(Level.None));

        // 配置里写数字也能读成枚举值：比 None 还大的同样等于全关，负数也不是合法级别，都要拦
        Assert.Throws<ArgumentException>(() => LoggerFactory.SetLevel((Level)7));
        Assert.Throws<ArgumentException>(() => LoggerFactory.SetLevel((Level)(-1)));

        // 单个类别设 None 照样可以：整类静音
        LoggerFactory.SetLevel("Noisy", Level.None);
        Assert.Equal(Level.None, LoggerFactory.GetLevel("Noisy.A"));
    }

    [Fact]
    public void 边写边调级别_不炸_顺序不变()
    {
        var provider = Configure();
        using var stop = new ManualResetEventSlim();
        var adjuster = new Thread(() =>
        {
            while (!stop.IsSet)
            {
                LoggerFactory.SetLevel("Game", Level.Trace);
                LoggerFactory.SetLevel("Game", Level.Info);
            }
        });
        adjuster.Start();
        try
        {
            var logger = LoggerFactory.Create("Game");
            // 两种级别下 Info 都放行，500 条必须全部写出且顺序不变
            for (var i = 0; i < 500; i++) logger.Info("info {Seq}", i);
        }
        finally
        {
            stop.Set();
            adjuster.Join();
        }

        Assert.Equal(Enumerable.Range(0, 500).Select(i => $"info {i}"), provider.Messages);
    }
}
