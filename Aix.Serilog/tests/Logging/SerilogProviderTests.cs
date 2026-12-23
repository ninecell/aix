using System.Text.RegularExpressions;
using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using LoggerFactory = Aix.Logging.LoggerFactory;
using Xunit;

// LoggerFactory 门面是进程级的，本类测试都会 Dispose / Config 它，测试类之间不并行
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aix.Serilog.Tests.Logging;

// Serilog 输出实现的端到端验证：实例传给 LoggerFactory.Config 接进门面、并发异步队列不丢不乱、滚动切分、模板与 scope 渲染
public sealed partial class SerilogProviderTests : IDisposable
{
    private const string FileTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    private static readonly Regex Line = new(
        @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[(?<level>[A-Z]{3})\] (?<category>\S+): (?<message>.*)$");

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-serilog-");

    public void Dispose()
    {
        LoggerFactory.Dispose();
        _dir.Delete(true);
    }

    // 与 Server.Prepare 同一步：按配置建好 Serilog 输出实例，交给 LoggerFactory.Config
    private static void UseSerilog(TestOptions options)
    {
        LoggerFactory.Config(options, new SerilogProvider(options));
    }

    private TestOptions FileOnly(string template = FileTemplate, int? maxSizeMB = null)
    {
        return TestOptions.Default with
        {
            Console = false,
            Template = template,
            File = new FileOptions { Path = Path.Combine(_dir.FullName, "test-.log"), MaxSizeMB = maxSizeMB }
        };
    }

    private FileInfo[] Files()
    {
        return _dir.GetFiles("test-*.log").OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
    }

    private string[] RawLines()
    {
        return Files().SelectMany(f => File.ReadAllLines(f.FullName)).ToArray();
    }

    private List<Match> ReadLines()
    {
        var lines = new List<Match>();
        foreach (var file in Files())
        foreach (var text in File.ReadAllLines(file.FullName))
        {
            var match = Line.Match(text);
            Assert.True(match.Success, $"Malformed line: {text}");
            lines.Add(match);
        }

        return lines;
    }

    private static string Message(Match line)
    {
        return line.Groups["message"].Value;
    }

    private string[] WriteViaLoggerAndReadBody(TestOptions options, Action<ILogger> write)
    {
        LoggerFactory.Dispose();
        UseSerilog(options);
        try
        {
            write(LoggerFactory.Create("Game.Lobby"));
        }
        finally
        {
            LoggerFactory.Dispose();
        }

        return RawLines().Skip(1).ToArray();
    }

    [Fact]
    public void Config前拿到的Logger_Config后自动切换到Serilog文件输出()
    {
        LoggerFactory.Dispose();
        // 先在未 Config 时拿 logger，模拟起服前低层模块缓存的 ILogger
        var early = LoggerFactory.Create("Early.Service");

        UseSerilog(FileOnly());
        try
        {
            early.Info("written after switch");
        }
        finally
        {
            LoggerFactory.Dispose();
        }

        var lines = ReadLines();
        Assert.Equal($"Logging started in process {Environment.ProcessId}", Message(lines[0]));
        Assert.Equal("Early.Service", lines[1].Groups["category"].Value);
        Assert.Equal("written after switch", Message(lines[1]));
    }

    [Fact]
    public void 并发写入_队列很小也一条不丢_每个写入方自己的顺序不变()
    {
        const int writers = 100;
        const int perWriter = 200;

        // 队列只有 16 格，100 个线程一起写必然排满，排满时写日志的调用要等而不是丢
        using (var provider = new SerilogProvider(FileOnly(), 16))
        {
            using var go = new ManualResetEventSlim();
            var threads = Enumerable.Range(0, writers).Select(writer =>
            {
                var logger = provider.CreateLogger($"Writer{writer}");
                var thread = new Thread(() =>
                {
                    go.Wait();
                    for (var seq = 0; seq < perWriter; seq++) logger.Info("writer {Writer} seq {Seq}", writer, seq);
                });
                thread.Start();
                return thread;
            }).ToList();

            go.Set();
            threads.ForEach(t => t.Join());
        }

        AssertPerWriterOrder(ReadLines(), writers, perWriter);
    }

    private static void AssertPerWriterOrder(List<Match> lines, int writers, int perWriter)
    {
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
    public void 自定义模板_整行按模板渲染()
    {
        var lines = WriteViaLoggerAndReadBody(
            FileOnly("{Timestamp:HH:mm:ss} [{Level:u3}] ({SourceContext}) {Message:l}{NewLine}{Exception}"),
            logger => logger.Error(new InvalidOperationException("boom"), "load failed"));

        Assert.Matches(@"^\d{2}:\d{2}:\d{2} \[ERR\] \(Game\.Lobby\) load failed$", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("System.InvalidOperationException: boom"));
    }

    [Fact]
    public void 自定义模板_消息里的参数名能直接当模板字段用()
    {
        var lines = WriteViaLoggerAndReadBody(
            FileOnly("[{Level:u3}] {Message:l} | id={Id}{NewLine}"),
            logger => logger.Info("player {Id} entered", 1001));

        Assert.Equal("[INF] player 1001 entered | id=1001", lines[0]);
    }

    [Fact]
    public void 自定义模板_模板里没有的属性渲染成空()
    {
        var lines = WriteViaLoggerAndReadBody(
            FileOnly("{Message:l}|{Missing}{NewLine}"),
            logger => logger.Info("hello"));

        Assert.Equal("hello|", lines[0]);
    }

    [Fact]
    public void 模板没带换行字段_日志连在一起不会自动换行()
    {
        LoggerFactory.Dispose();
        UseSerilog(FileOnly("{Message:l}"));
        try
        {
            var logger = LoggerFactory.Create("Game.Lobby");
            logger.Info("first");
            logger.Info("second");
        }
        finally
        {
            LoggerFactory.Dispose();
        }

        var lines = RawLines();
        Assert.Single(lines);
        Assert.EndsWith("firstsecond", lines[0]);
    }

    [Fact]
    public void 模板配了MessageTemplate_经Serilog管道模板原文随行输出()
    {
        var lines = WriteViaLoggerAndReadBody(
            FileOnly("[{MessageTemplate}|{MessageTemplate:l}] {Message:l}{NewLine}"),
            logger =>
            {
                logger.Info("player {Id} entered", 1001);
                logger.Info("tick {Seq}", 7);
            });

        Assert.Equal("[player {Id} entered|player {Id} entered] player 1001 entered", lines[0]);
        Assert.Equal("[tick {Seq}|tick {Seq}] tick 7", lines[1]);
    }

    [Fact]
    public void 模板边界写法_与内置控制台实现渲染口径一致()
    {
        var options = FileOnly(
            "{Level:u2}|{Level:w}|{Level:3}|{Level:u0}|[{Level,-5:u3}][{Level,5:u3}]|{bad name}|{Level,+5} {Message:l}{NewLine}") with
        {
            Level = new Dictionary<string, Level> { ["default"] = Level.Trace }
        };

        var lines = WriteViaLoggerAndReadBody(options, logger =>
        {
            logger.Log(LogLevel.Trace, "t");
            logger.Debug("d");
            logger.Info("i");
            logger.Log(LogLevel.Critical, "f");
        });

        Assert.Equal(
        [
            "VB|verbose|Verbose||[VRB  ][  VRB]|{bad name}|{Level,+5} t",
            "DE|debug|Debug||[DBG  ][  DBG]|{bad name}|{Level,+5} d",
            "IN|information|Information||[INF  ][  INF]|{bad name}|{Level,+5} i",
            "FA|fatal|Fatal||[FTL  ][  FTL]|{bad name}|{Level,+5} f"
        ], lines);
    }

    // 测试用的配置：只给这里用得到的几项，默认值与服务端的 LoggerSection 一致（只输出控制台、默认行格式、不写文件）
    private sealed record TestOptions : ILoggerOptions
    {
        public static TestOptions Default => new();

        public Dictionary<string, Level> Level { get; init; } = [];
        public bool Console { get; init; } = true;
        public string Template { get; init; } = LoggerFactory.DefaultTemplate;
        public FileOptions File { get; init; } = new();
    }
}
