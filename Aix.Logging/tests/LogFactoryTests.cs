using System.Text.RegularExpressions;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LogFactoryTests : LogTestBase
{
    [Fact]
    public void 并发写入_队列很小也一条不丢_每个写入方自己的顺序不变()
    {
        const int writers = 100;
        const int perWriter = 200;

        // 队列只有 16 格，100 个线程一起写必然排满，排满时写日志的调用要等而不是丢
        using (var factory = new LogFactory(FileOnly(), 16))
        {
            using var go = new ManualResetEventSlim();
            var threads = new List<Thread>();
            for (var w = 0; w < writers; w++)
            {
                var logger = factory.CreateLogger($"Writer{w}");
                var writer = w;
                var thread = new Thread(() =>
                {
                    go.Wait();
                    for (var seq = 0; seq < perWriter; seq++) logger.Info("writer {Writer} seq {Seq}", writer, seq);
                });
                thread.Start();
                threads.Add(thread);
            }

            go.Set();
            threads.ForEach(t => t.Join());
        }

        var lines = ReadLines();
        Assert.Equal($"Logging started in process {Environment.ProcessId}", Message(lines[0]));
        Assert.Equal(1 + writers * perWriter, lines.Count);

        var next = new int[writers];
        foreach (var line in lines.Skip(1))
        {
            var body = Regex.Match(Message(line), @"^writer (\d+) seq (\d+)$");
            Assert.True(body.Success, Message(line));
            var writer = int.Parse(body.Groups[1].Value);
            Assert.Equal($"Writer{writer}", line.Groups["category"].Value);
            Assert.Equal(next[writer], int.Parse(body.Groups[2].Value));
            next[writer]++;
        }
    }

    [Fact]
    public void 级别_按类别前缀单独指定_只在点号处匹配_最长的生效()
    {
        var options = FileOnly() with
        {
            Level = new Dictionary<string, Level>
            {
                ["default"] = Level.Info,
                ["Noisy"] = Level.Warn,
                ["Noisy.Detail"] = Level.Debug,
                ["Muted"] = Level.None
            }
        };

        using (var factory = new LogFactory(options))
        {
            Write(factory, "App", Level.Debug);
            Write(factory, "App", Level.Info);
            Write(factory, "Noisy.Sub", Level.Info);
            Write(factory, "Noisy.Sub", Level.Warn);
            Write(factory, "Noisy.Detail.Inner", Level.Debug);
            Write(factory, "NoisyNeighbor", Level.Info);
            Write(factory, "Muted", Level.Fatal);
        }

        var written = ReadLines().Skip(1).Select(Message).ToArray();
        Assert.Equal(
            new[] { "App Info", "Noisy.Sub Warn", "Noisy.Detail.Inner Debug", "NoisyNeighbor Info" },
            written);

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
    public void 滚动_单个文件写满上限后换新文件接着写_一条不丢()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 每条约 1 KB，共约 1.5 MB，超过 1 MB 上限
        using (var factory = new LogFactory(FileOnly(maxSizeMB: 1)))
        {
            var logger = factory.CreateLogger("Roll");
            for (var seq = 0; seq < count; seq++) logger.Info("{Seq} {Padding}", seq, padding);
        }

        Assert.True(_dir.GetFiles("test-*.log").Length >= 2);
        var written = ReadLines().Skip(1).Select(line => int.Parse(Message(line).Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(0, count), written);
    }

    [Fact]
    public void 创建_文件写不进去时直接抛出()
    {
        // 同名文件挡住，日志目录建不出来
        var blocker = Path.Combine(_dir.FullName, "blocker");
        File.WriteAllText(blocker, "");
        var options = new RootOptions
        {
            Console = false,
            File = new FileOptions { Path = Path.Combine(blocker, "logs", "test-.log") }
        };

        var e = Assert.Throws<IOException>(() => new LogFactory(options));
        Assert.StartsWith("Cannot write log file", e.Message);
    }

    [Fact]
    public void 滚动_不配大小上限_只按天换文件()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 每条约 1 KB，共约 1.5 MB；不配上限时全部进当天同一个文件
        using (var factory = new LogFactory(FileOnly()))
        {
            var logger = factory.CreateLogger("Roll");
            for (var seq = 0; seq < count; seq++) logger.Info("{Seq} {Padding}", seq, padding);
        }

        Assert.Single(_dir.GetFiles("test-*.log"));
        var written = ReadLines().Skip(1).Select(line => int.Parse(Message(line).Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(0, count), written);
    }

    [Fact]
    public void 创建_配置值不合法时抛出()
    {
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly(maxSizeMB: 0)));
        Assert.Throws<ArgumentException>(() =>
            new LogFactory(FileOnly() with { File = FileOnly().File with { RetainDays = 0 } }));
    }

    [Fact]
    public void Default_全默认_只输出控制台_Info及以上_不写文件()
    {
        var options = RootOptions.Default;

        Assert.True(options.Console);
        Assert.Empty(options.Level); // 没写 default 键 = 默认级别 Info,由 LogFactory 兜底
        using (var factory = new LogFactory(options))
            Assert.Equal(Level.Info, factory.GetLevel("anybody"));
        Assert.Equal("{Timestamp:HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}",
            options.Template);
        Assert.Equal("", options.File.Path);
    }

    [Fact]
    public void 控制台输出_按行格式写到标准输出()
    {
        // 换掉标准输出把控制台那路接住；写入线程在工厂释放前会把队列写完，都发生在换回标准输出之前
        var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            using (var factory = new LogFactory(new RootOptions()))
            {
                factory.CreateLogger("Game.Lobby").Info("hello console");
            }
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Matches(
            @"^\d{2}:\d{2}:\d{2}\.\d{3} \[INF\] Game\.Lobby: hello console\r?\n$",
            output.ToString());
    }
}
