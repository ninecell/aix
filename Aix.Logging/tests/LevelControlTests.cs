using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LevelControlTests
{
    private static (LogFactory Factory, CapturingProvider Provider) Create(TestOptions? options = null)
    {
        var provider = new CapturingProvider();
        return (TestFactory.Create(options ?? new TestOptions(), _ => provider), provider);
    }

    [Fact]
    public void 运行时调级别_同一个logger对象立即生效()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            var logger = factory.CreateLogger("Game");
            logger.Info("info 1");
            logger.Debug("dbg 1");
            factory.SetLevel("Game", Level.Debug);
            logger.Debug("dbg 2");
            factory.ClearLevel("Game");
            logger.Debug("dbg 3");
        }

        Assert.Equal(new[] { "info 1", "dbg 2" }, provider.Messages);
    }

    [Fact]
    public void 条目按前缀作用_只影响目标()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            factory.SetLevel("Game", Level.Trace);
            factory.CreateLogger("Game.Room").Log(LogLevel.Trace, "room trace");
            factory.CreateLogger("Other").Log(LogLevel.Trace, "other trace");
        }

        Assert.Equal(new[] { "room trace" }, provider.Messages);
    }

    [Fact]
    public void 实例条目只影响该实例_不影响兄弟实例()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            var room5 = factory.CreateLogger("Game.Room.room-5");
            var room6 = factory.CreateLogger("Game.Room.room-6");
            factory.SetLevel("Game.Room.room-5", Level.Trace);
            room5.Log(LogLevel.Trace, "five");
            room6.Log(LogLevel.Trace, "six");
        }

        Assert.Equal(new[] { "five" }, provider.Messages);
    }

    [Fact]
    public void 运行时条目与配置条目同台竞争_最长的赢()
    {
        var (factory, provider) = Create(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Error,
                ["Game.Room"] = Level.Warn
            }
        });

        using (factory)
        {
            factory.SetLevel("Game", Level.Trace);
            var logger = factory.CreateLogger("Game.Room.x");
            logger.Log(LogLevel.Trace, "t1");
            logger.Warn("w1");
            factory.SetLevel("Game.Room", Level.Trace);
            logger.Log(LogLevel.Trace, "t2");
            factory.ClearLevel("Game.Room");
            logger.Log(LogLevel.Trace, "t3");
        }

        // t1 不写：配置的 Game.Room=warn 比运行时的 Game=trace 更长，赢；t3 不写：运行时条目删掉，露回配置的 warn
        Assert.Equal(new[] { "w1", "t2" }, provider.Messages);
    }

    [Fact]
    public void 调默认级别_影响所有没有条目的类别()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            factory.SetLevel(Level.Trace);
            factory.CreateLogger("A").Log(LogLevel.Trace, "a");
            factory.SetLevel(Level.Error);
            factory.CreateLogger("B").Warn("b");
        }

        Assert.Equal(new[] { "a" }, provider.Messages);
    }

    [Fact]
    public void 不走短名直接调Log也被闸门拦住()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            var logger = factory.CreateLogger("Raw");
            logger.Log(LogLevel.Debug, "raw 1");
            factory.SetLevel("Raw", Level.Debug);
            logger.Log(LogLevel.Debug, "raw 2");
        }

        Assert.Equal(new[] { "raw 2" }, provider.Messages);
    }

    [Fact]
    public void GetLevel_给出名字当前生效的级别()
    {
        var (factory, _) = Create(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Info,
                ["Game"] = Level.Warn
            }
        });

        using (factory)
        {
            Assert.Equal(Level.Warn, factory.GetLevel("Game.Room.5"));
            factory.SetLevel("Game.Room.5", Level.Trace);
            Assert.Equal(Level.Trace, factory.GetLevel("Game.Room.5"));
            Assert.Equal(Level.Warn, factory.GetLevel("Game.Other"));
            factory.ClearLevel("Game.Room.5");
            Assert.Equal(Level.Warn, factory.GetLevel("Game.Room.5"));
        }
    }

    [Fact]
    public void 名字空白_调级别和查级别都直接抛出()
    {
        var (factory, _) = Create();
        using (factory)
        {
            Assert.Throws<ArgumentException>(() => factory.SetLevel(" ", Level.Debug));
            Assert.Throws<ArgumentException>(() => factory.ClearLevel(""));
            Assert.Throws<ArgumentException>(() => factory.GetLevel(" "));
        }
    }

    [Fact]
    public void 类别名不分大小写_配置与运行时条目都认()
    {
        var (factory, _) = Create(new TestOptions
        {
            Level = new Dictionary<string, Level>
            {
                ["DEFAULT"] = Level.Warn,
                ["game"] = Level.Debug
            }
        });

        using (factory)
        {
            Assert.Equal(Level.Warn, factory.GetLevel("Other"));
            Assert.Equal(Level.Debug, factory.GetLevel("Game.Lobby"));
            factory.SetLevel("GAME.ROOM", Level.Trace);
            Assert.Equal(Level.Trace, factory.GetLevel("Game.Room.room-5"));
            factory.ClearLevel("game.room");
            Assert.Equal(Level.Debug, factory.GetLevel("Game.Room.room-5"));
        }
    }

    [Fact]
    public void 默认级别不能是None_配置和运行时都直接抛出()
    {
        var bad = new TestOptions { Level = new Dictionary<string, Level> { ["default"] = Level.None } };
        Assert.Throws<ArgumentException>(() => TestFactory.Create(bad, _ => new CapturingProvider()));

        var (factory, _) = Create();
        using (factory)
        {
            Assert.Throws<ArgumentException>(() => factory.SetLevel(Level.None));

            // 配置里写数字也能读成枚举值：比 None 还大的同样等于全关，负数也不是合法级别，都要拦
            Assert.Throws<ArgumentException>(() => factory.SetLevel((Level)7));
            Assert.Throws<ArgumentException>(() => factory.SetLevel((Level)(-1)));

            // 单个类别设 None 照样可以：整类静音
            factory.SetLevel("Noisy", Level.None);
            Assert.Equal(Level.None, factory.GetLevel("Noisy.A"));
        }
    }

    [Fact]
    public void 边写边调级别_不炸_顺序不变()
    {
        var (factory, provider) = Create();
        using (factory)
        {
            using var stop = new ManualResetEventSlim();
            var adjuster = new Thread(() =>
            {
                while (!stop.IsSet)
                {
                    factory.SetLevel("Game", Level.Trace);
                    factory.SetLevel("Game", Level.Info);
                }
            });
            adjuster.Start();
            var logger = factory.CreateLogger("Game");
            for (var i = 0; i < 500; i++)
                // 两种级别下 Info 都放行，500 条必须全部写出且顺序不变
                logger.Info("info {Seq}", i);
            stop.Set();
            adjuster.Join();
        }

        Assert.Equal(Enumerable.Range(0, 500).Select(i => $"info {i}"), provider.Messages);
    }
}
