using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LevelControlTests : IDisposable
{
    // 每行：时间 [级别] 类别: 消息
    private static readonly Regex Line = new(
        @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[(?<level>[A-Z]{3})\] (?<category>\S+): (?<message>.*)$");

    // 每个测试一个临时目录，日志文件都写在这里
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-logging-");

    public void Dispose() => _dir.Delete(recursive: true);

    private LoggingOptions FileOnly() => new()
    {
        Console = false,
        File = new LogFileOptions { Path = Path.Combine(_dir.FullName, "test-.log") },
    };

    private List<Match> ReadLines()
    {
        var lines = new List<Match>();
        foreach (FileInfo file in _dir.GetFiles("test-*.log").OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            foreach (string text in File.ReadAllLines(file.FullName))
            {
                Match match = Line.Match(text);
                Assert.True(match.Success, $"Malformed line: {text}");
                lines.Add(match);
            }
        }
        return lines;
    }

    // 第一行是框架自己写的启动行，跳过
    private string[] Messages() => ReadLines().Skip(1).Select(m => m.Groups["message"].Value).ToArray();

    [Fact]
    public void 运行时调级别_同一个logger对象立即生效()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            ILogger logger = factory.CreateLogger("Game");
            logger.Info("info 1");
            logger.Debug("dbg 1");
            factory.SetLevel("Game", Level.Debug);
            logger.Debug("dbg 2");
            factory.ClearLevel("Game");
            logger.Debug("dbg 3");
        }

        Assert.Equal(new[] { "info 1", "dbg 2" }, Messages());
    }

    [Fact]
    public void 条目按前缀作用_只影响目标()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            factory.SetLevel("Game", Level.Trace);
            factory.CreateLogger("Game.Room").Trace("room trace");
            factory.CreateLogger("Other").Trace("other trace");
        }

        Assert.Equal(new[] { "room trace" }, Messages());
    }

    [Fact]
    public void 实例条目只影响该实例_不影响兄弟实例()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            ILogger room5 = factory.CreateLogger("Game.Room.room-5");
            ILogger room6 = factory.CreateLogger("Game.Room.room-6");
            factory.SetLevel("Game.Room.room-5", Level.Trace);
            room5.Trace("five");
            room6.Trace("six");
        }

        Assert.Equal(new[] { "five" }, Messages());
    }

    [Fact]
    public void 运行时条目与配置条目同台竞争_最长的赢()
    {
        LoggingOptions options = FileOnly() with
        {
            Level = new LogLevelOptions
            {
                Default = Level.Error,
                Categories = new() { ["Game.Room"] = Level.Warn },
            },
        };

        using (var factory = new LogFactory(options))
        {
            factory.SetLevel("Game", Level.Trace);
            ILogger logger = factory.CreateLogger("Game.Room.x");
            logger.Trace("t1");
            logger.Warn("w1");
            factory.SetLevel("Game.Room", Level.Trace);
            logger.Trace("t2");
            factory.ClearLevel("Game.Room");
            logger.Trace("t3");
        }

        // t1 不写：配置的 Game.Room=warn 比运行时的 Game=trace 更长，赢；t3 不写：运行时条目删掉，露回配置的 warn
        Assert.Equal(new[] { "w1", "t2" }, Messages());
    }

    [Fact]
    public void 调默认级别_影响所有没有条目的类别()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            factory.SetLevel(Level.Trace);
            factory.CreateLogger("A").Trace("a");
            factory.SetLevel(Level.Error);
            factory.CreateLogger("B").Warn("b");
        }

        Assert.Equal(new[] { "a" }, Messages());
    }

    [Fact]
    public void MEL的Log直调也被闸门拦住()
    {
        using (var factory = new LogFactory(FileOnly()))
        {
            ILogger logger = factory.CreateLogger("Raw");
            logger.Log(LogLevel.Debug, "raw 1");
            factory.SetLevel("Raw", Level.Debug);
            logger.Log(LogLevel.Debug, "raw 2");
        }

        Assert.Equal(new[] { "raw 2" }, Messages());
    }

    [Fact]
    public void GetLevel_给出名字当前生效的级别()
    {
        LoggingOptions options = FileOnly() with
        {
            Level = new LogLevelOptions
            {
                Default = Level.Info,
                Categories = new() { ["Game"] = Level.Warn },
            },
        };

        using var factory = new LogFactory(options);
        Assert.Equal(Level.Warn, factory.GetLevel("Game.Room.5"));
        factory.SetLevel("Game.Room.5", Level.Trace);
        Assert.Equal(Level.Trace, factory.GetLevel("Game.Room.5"));
        Assert.Equal(Level.Warn, factory.GetLevel("Game.Other"));
        factory.ClearLevel("Game.Room.5");
        Assert.Equal(Level.Warn, factory.GetLevel("Game.Room.5"));
    }

    [Fact]
    public void 名字空白_调级别直接抛出()
    {
        using var factory = new LogFactory(FileOnly());

        Assert.Throws<ArgumentException>(() => factory.SetLevel(" ", Level.Debug));
        Assert.Throws<ArgumentException>(() => factory.ClearLevel(""));
    }

    [Fact]
    public void 边写边调级别_不炸_文件完好()
    {
        using (var factory = new LogFactory(FileOnly(), queueCapacity: 64))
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
            ILogger logger = factory.CreateLogger("Game");
            for (int i = 0; i < 500; i++)
            {
                // 两种级别下 Info 都放行，500 条必须全部落盘且顺序不变
                logger.Info("info {Seq}", i);
            }
            stop.Set();
            adjuster.Join();
        }

        Assert.Equal(Enumerable.Range(0, 500).Select(i => $"info {i}"), Messages());
    }
}
