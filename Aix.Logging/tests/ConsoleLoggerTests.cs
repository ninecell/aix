using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class ConsoleLoggerTests
{
    private static readonly DateTimeOffset FixedTimestamp = new(2026, 12, 14, 9, 30, 5, 123, TimeSpan.Zero);

    private static string WriteWithTemplate(string template, Action<ILogger> write)
    {
        var options = new TestOptions
        {
            Console = true,
            Template = template,
            Level = new Dictionary<string, Level> { ["default"] = Level.Trace }
        };

        return ConsoleCapture.Run(() =>
        {
            using var factory = TestFactory.Create(options);
            write(factory.CreateLogger("Game.Lobby"));
        });
    }

    private static string RenderAt(
        string template,
        string message,
        IReadOnlyList<KeyValuePair<string, object?>>? properties = null,
        LogLevel level = LogLevel.Information,
        Exception? exception = null)
    {
        var entry = new LogEntry<IReadOnlyList<KeyValuePair<string, object?>>>(
            "Game.Lobby",
            level,
            properties ?? [],
            exception,
            (_, _) => message,
            FixedTimestamp);
        return OutputTemplate.Parse(template).Render(in entry);
    }

    [Fact]
    public void 自定义模板_时间级别类别消息异常全部按模板渲染()
    {
        var output = WriteWithTemplate(
            "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] ({SourceContext}) {Message:l}{NewLine}{Exception}",
            logger => logger.Error(new InvalidOperationException("boom"), "load failed"));

        var lines = output.Replace("\r\n", "\n").Split('\n');
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[ERR\] \(Game\.Lobby\) load failed$", lines[0]);
        Assert.StartsWith("System.InvalidOperationException: boom", lines[1]);
        // 异常后自带换行，最后一项为空串
        Assert.Equal("", lines[^1]);
    }

    [Fact]
    public void 模板渲染_固定时间戳精确格式与异常堆栈()
    {
        var output = RenderAt(
            "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] ({SourceContext}) {Message:l}{NewLine}{Exception}",
            "load failed",
            level: LogLevel.Error,
            exception: new InvalidOperationException("boom"));

        var lines = output.Replace("\r\n", "\n").Split('\n');
        Assert.Equal("2026-12-14 09:30:05.123 [ERR] (Game.Lobby) load failed", lines[0]);
        Assert.StartsWith("System.InvalidOperationException: boom", lines[1]);
        Assert.Equal("", lines[^1]);
    }

    [Fact]
    public void 默认模板_固定时间戳按年月日时分秒加三位小数渲染()
    {
        // 特意挑下午三点四十五：格式串里误写成小写 hh 会按 12 小时制渲染成 03，MM、mm 写反会在月日那格渲染出 45
        var entry = new LogEntry<IReadOnlyList<KeyValuePair<string, object?>>>(
            "Game.Lobby",
            LogLevel.Information,
            [],
            null,
            (_, _) => "hello default",
            new DateTimeOffset(2026, 12, 14, 15, 45, 6, 789, TimeSpan.Zero));

        // 末段是秒和毫秒连写：06 秒 789 毫秒 → 06789
        Assert.Equal(
            "2026.1214.1545.06789 [INF] Game.Lobby: hello default" + Environment.NewLine,
            OutputTemplate.Parse(Logger.DefaultTemplate).Render(in entry));
    }

    [Fact]
    public void 级别格式_支持各宽度缩写与大小写与宽松兜底_对齐Serilog()
    {
        var output = WriteWithTemplate(
            "{Level:u1}|{Level:u2}|{Level:u3}|{Level:u4}|{Level:u15}|{Level:w2}|{Level:t3}|{Level:u}|{Level:w}|{Level:t}|{Level:3}|{Level:u0} {Message:l}{NewLine}",
            logger =>
            {
                logger.Log(LogLevel.Trace, "t");
                logger.Debug("d");
                logger.Info("i");
                logger.Warn("w");
                logger.Error("e");
                logger.Log(LogLevel.Critical, "f");
            });

        var lines = output.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
        [
            "V|VB|VRB|VERB|VERBOSE|vb|Vrb|VERBOSE|verbose|Verbose|Verbose| t",
            "D|DE|DBG|DBUG|DEBUG|de|Dbg|DEBUG|debug|Debug|Debug| d",
            "I|IN|INF|INFO|INFORMATION|in|Inf|INFORMATION|information|Information|Information| i",
            "W|WN|WRN|WARN|WARNING|wn|Wrn|WARNING|warning|Warning|Warning| w",
            "E|ER|ERR|EROR|ERROR|er|Err|ERROR|error|Error|Error| e",
            "F|FA|FTL|FATL|FATAL|fa|Ftl|FATAL|fatal|Fatal|Fatal| f"
        ], lines);
    }

    [Fact]
    public void 对齐宽度_左对齐右对齐与组合格式()
    {
        var output = RenderAt(
            "[{Level,-5:u3}][{Level,5:u3}][{Timestamp,10:HH:mm:ss}][{Id,4:D2}][{Level,-2:u3}] {Message:l}{NewLine}",
            "item 7",
            [new("Id", 7)]);

        Assert.Equal("[INF  ][  INF][  09:30:05][  07][INF] item 7\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 写坏的占位符_原样当文本输出不报错()
    {
        var output = WriteWithTemplate(
            "{Message:l}|{bad name}|{Level,}|{Level,:u3}|{Level,+5}|{Level,-2147483648}|}|{{lit}}|{unclosed",
            logger => logger.Info("ok"));

        Assert.Equal("ok|{bad name}|{Level,}|{Level,:u3}|{Level,+5}|{Level,-2147483648}|}|{lit}|{unclosed", output);
    }

    [Fact]
    public void 属性格式_字符串认uw大小写_数值按NET格式串_冒号后的逗号属于格式串()
    {
        var output = RenderAt(
            "{Timestamp:HH,mm}|{Name:u}|{Name:w}|{Name:x}|{Ratio:F1}|{Id,6:D4} {Message:l}{NewLine}",
            "ok AbC 0.256 7",
            [new("Name", "AbC"), new("Ratio", 0.256), new("Id", 7)]);

        // {Timestamp:HH,mm} 的逗号在冒号后面，是格式串的一部分，不是对齐宽度；{Id,6:D4} 才是对齐宽度加格式
        Assert.Equal("09,30|ABC|abc|AbC|0.3|  0007 ok AbC 0.256 7\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 日期格式串写坏了_退回不带格式的时间_不让一条日志打挂调用方()
    {
        // 单字符 Q 不是合法的标准日期格式说明符，DateTimeOffset.ToString 会抛 FormatException，渲染层需兜底
        var output = RenderAt("{Timestamp:Q} {Message:l}{NewLine}", "ok");

        Assert.Equal("12/14/2026 09:30:05 +00:00 ok\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 自定义模板_消息里的参数名能直接当模板字段用()
    {
        var output = WriteWithTemplate(
            "[{Level:u3}] {Message:l} | id={Id}{NewLine}",
            logger => logger.Info("player {Id} entered", 1001));

        Assert.Equal("[INF] player 1001 entered | id=1001\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 缺失属性不输出也不补对齐空格_null属性渲染为null并参与对齐()
    {
        var output = WriteWithTemplate(
            "[{Missing,10}][{Missing,-10}]|{X}|[{X,6}][{X,-6}] {Message:l}{NewLine}",
            logger => logger.Info("v={X}", (object?)null));

        Assert.Equal("[][]|null|[  null][null  ] v=(null)\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void SourceContext与MessageTemplate支持uw大小写格式()
    {
        var output = WriteWithTemplate(
            "{SourceContext:u}|{SourceContext:w}|{MessageTemplate:u}|{MessageTemplate:w} {Message:l}{NewLine}",
            logger => logger.Info("Hello {Id}", 1));

        Assert.Equal("GAME.LOBBY|game.lobby|HELLO {ID}|hello {id} Hello 1\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 异常ToString抛错时兜底输出_不打挂调用方()
    {
        var output = WriteWithTemplate(
            "{Message:l}{NewLine}{Exception}",
            logger => logger.Error(new BrokenToStringException(), "failed"));

        var lines = output.Replace("\r\n", "\n").Split('\n');
        Assert.Equal("failed", lines[0]);
        Assert.Contains("[Exception.ToString() failed: bad to-string]", lines[1]);
        Assert.Contains(nameof(BrokenToStringException), lines[1]);
    }

    [Fact]
    public void 自定义模板_MessageTemplate和带l后缀都随行渲染()
    {
        var output = WriteWithTemplate(
            "[{MessageTemplate}|{MessageTemplate:l}] {Message:l}{NewLine}",
            logger =>
            {
                logger.Info("player {Id} entered", 1001);
                logger.Info("tick {Seq}", 7);
            });

        var lines = output.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
        [
            "[player {Id} entered|player {Id} entered] player 1001 entered",
            "[tick {Seq}|tick {Seq}] tick 7"
        ], lines);
    }

    [Fact]
    public void 模板没带换行字段_日志连在一起不会自动换行()
    {
        var output = WriteWithTemplate(
            "{Message:l}",
            logger =>
            {
                logger.Info("first");
                logger.Info("second");
            });

        Assert.Equal("firstsecond", output);
    }

    [Fact]
    public void 转义大括号_双大括号渲染成字面大括号()
    {
        var output = WriteWithTemplate(
            "{{{SourceContext}}} {Message:l}{NewLine}",
            logger => logger.Info("ok"));

        Assert.Equal("{Game.Lobby} ok\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Console为false_不输出到标准输出()
    {
        var output = ConsoleCapture.Run(() =>
        {
            using var factory = TestFactory.Create(new TestOptions { Console = false });
            factory.CreateLogger("Game").Info("silent");
        });

        Assert.Equal("", output);
    }

    [Fact]
    public void 配置了文件路径_内置控制台实现直接抛出()
    {
        var options = new TestOptions
        {
            Console = true,
            File = new FileOptions { Path = "logs/game-.log" }
        };

        var ex = Assert.Throws<NotSupportedException>(() => TestFactory.Create(options));
        Assert.Contains("file.path", ex.Message);
    }

    [Fact]
    public void 多线程并发写控制台_一条不丢且单行完整()
    {
        const int writers = 16;
        const int perWriter = 50;

        var output = ConsoleCapture.Run(() =>
        {
            using var factory = TestFactory.Create(new TestOptions
            {
                Console = true,
                Template = "{SourceContext}:{Message:l}{NewLine}"
            });
            using var go = new ManualResetEventSlim();
            var threads = new List<Thread>();
            for (var w = 0; w < writers; w++)
            {
                var logger = factory.CreateLogger($"W{w}");
                var id = w;
                var t = new Thread(() =>
                {
                    go.Wait();
                    for (var i = 0; i < perWriter; i++) logger.Info("{Id}-{Seq}", id, i);
                });
                t.Start();
                threads.Add(t);
            }

            go.Set();
            threads.ForEach(t => t.Join());
        });

        var lines = output.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(writers * perWriter, lines.Length);
        foreach (var line in lines) Assert.Matches(@"^W\d+:\d+-\d+$", line);
    }

    private sealed class BrokenToStringException : Exception
    {
        public override string ToString()
        {
            throw new InvalidOperationException("bad to-string");
        }
    }
}
