using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class LogFactoryTests : IDisposable
{
    // 每行：时间 [级别] 类别: 消息
    private static readonly Regex Line = new(
        @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[(?<level>[A-Z]{3})\] (?<category>\S+): (?<message>.*)$");

    // 每个测试一个临时目录，日志文件都写在这里
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-logging-");

    public void Dispose() => _dir.Delete(recursive: true);

    private LoggingOptions FileOnly(int maxSizeMB = 100) => new()
    {
        Console = false,
        File = new LogFileOptions { Path = Path.Combine(_dir.FullName, "test-.log"), MaxSizeMB = maxSizeMB },
    };

    // 按文件名排序读出全部行：test-20261013.log 排在 test-20261013_001.log 之前，正好是写入的先后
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

    private static string Message(Match line) => line.Groups["message"].Value;

    [Fact]
    public void 并发写入_队列很小也一条不丢_每个写入方自己的顺序不变()
    {
        const int writers = 100;
        const int perWriter = 200;

        // 队列只有 16 格，100 个线程一起写必然排满，排满时写日志的调用要等而不是丢
        using (var factory = new LogFactory(FileOnly(), queueCapacity: 16))
        {
            using var go = new ManualResetEventSlim();
            var threads = new List<Thread>();
            for (int w = 0; w < writers; w++)
            {
                ILogger logger = factory.CreateLogger($"Writer{w}");
                int writer = w;
                var thread = new Thread(() =>
                {
                    go.Wait();
                    for (int seq = 0; seq < perWriter; seq++)
                    {
                        logger.Info("writer {Writer} seq {Seq}", writer, seq);
                    }
                });
                thread.Start();
                threads.Add(thread);
            }
            go.Set();
            threads.ForEach(t => t.Join());
        }

        List<Match> lines = ReadLines();
        Assert.Equal($"Logging started in process {Environment.ProcessId}", Message(lines[0]));
        Assert.Equal(1 + writers * perWriter, lines.Count);

        var next = new int[writers];
        foreach (Match line in lines.Skip(1))
        {
            Match body = Regex.Match(Message(line), @"^writer (\d+) seq (\d+)$");
            Assert.True(body.Success, Message(line));
            int writer = int.Parse(body.Groups[1].Value);
            Assert.Equal($"Writer{writer}", line.Groups["category"].Value);
            Assert.Equal(next[writer], int.Parse(body.Groups[2].Value));
            next[writer]++;
        }
    }

    [Fact]
    public void 级别_按类别前缀单独指定_只在点号处匹配_最长的生效()
    {
        LoggingOptions options = FileOnly() with
        {
            Level = new LogLevelOptions
            {
                Default = LogLevel.Information,
                Categories = new()
                {
                    ["Noisy"] = LogLevel.Warning,
                    ["Noisy.Detail"] = LogLevel.Debug,
                    ["Muted"] = LogLevel.None,
                },
            },
        };

        using (var factory = new LogFactory(options))
        {
            Write(factory, "App", LogLevel.Debug);
            Write(factory, "App", LogLevel.Information);
            Write(factory, "Noisy.Sub", LogLevel.Information);
            Write(factory, "Noisy.Sub", LogLevel.Warning);
            Write(factory, "Noisy.Detail.Inner", LogLevel.Debug);
            Write(factory, "NoisyNeighbor", LogLevel.Information);
            Write(factory, "Muted", LogLevel.Critical);
        }

        string[] written = ReadLines().Skip(1).Select(Message).ToArray();
        Assert.Equal(
            new[] { "App Information", "Noisy.Sub Warning", "Noisy.Detail.Inner Debug", "NoisyNeighbor Information" },
            written);

        static void Write(LogFactory factory, string category, LogLevel level) =>
            factory.CreateLogger(category).Log(level, "{Category} {Severity}", category, level);
    }

    [Fact]
    public void 滚动_单个文件写满上限后换新文件接着写_一条不丢()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 每条约 1 KB，共约 1.5 MB，超过 1 MB 上限
        using (var factory = new LogFactory(FileOnly(maxSizeMB: 1)))
        {
            ILogger logger = factory.CreateLogger("Roll");
            for (int seq = 0; seq < count; seq++)
            {
                logger.Info("{Seq} {Padding}", seq, padding);
            }
        }

        Assert.True(_dir.GetFiles("test-*.log").Length >= 2);
        int[] written = ReadLines().Skip(1).Select(line => int.Parse(Message(line).Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(0, count), written);
    }

    [Fact]
    public void 创建_文件写不进去时直接抛出()
    {
        // 同名文件挡住，日志目录建不出来
        string blocker = Path.Combine(_dir.FullName, "blocker");
        File.WriteAllText(blocker, "");
        var options = new LoggingOptions
        {
            Console = false,
            File = new LogFileOptions { Path = Path.Combine(blocker, "logs", "test-.log") },
        };

        var e = Assert.Throws<IOException>(() => new LogFactory(options));
        Assert.StartsWith("Cannot write log file", e.Message);
    }

    [Fact]
    public void 创建_配置值不合法时抛出()
    {
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly(maxSizeMB: 0)));
        Assert.Throws<ArgumentException>(() =>
            new LogFactory(FileOnly() with { File = FileOnly().File with { RetainDays = 0 } }));
    }
}
