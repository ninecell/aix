using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class OutputTemplateTests : IDisposable
{
    // 每个测试一个临时目录，日志文件都写在这里
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-logging-");

    public void Dispose() => _dir.Delete(recursive: true);

    private LoggingOptions FileOnly(string outputTemplate = "") => new()
    {
        Console = false,
        OutputTemplate = outputTemplate,
        File = new LogFileOptions { Path = Path.Combine(_dir.FullName, "test-.log") },
    };

    // 写一条日志后读出文件的原始行；第一行是框架自己写的启动行，跳过
    private string[] WriteAndReadBody(LoggingOptions options, Action<ILogger> write)
    {
        using (var factory = new LogFactory(options))
        {
            write(factory.CreateLogger("Game.Lobby"));
        }
        return _dir.GetFiles("test-*.log")
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .SelectMany(f => File.ReadAllLines(f.FullName))
            .Skip(1)
            .ToArray();
    }

    [Fact]
    public void 自定义模板_整行按模板渲染()
    {
        string[] lines = WriteAndReadBody(
            FileOnly("{Timestamp:HH:mm:ss} [{Level:u3}] ({SourceContext}) {Message:l}{NewLine}{Exception}"),
            logger => logger.Error(new InvalidOperationException("boom"), "load failed"));

        Assert.Matches(@"^\d{2}:\d{2}:\d{2} \[ERR\] \(Game\.Lobby\) load failed$", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("System.InvalidOperationException: boom"));
    }

    [Fact]
    public void 自定义模板_消息里的参数名能直接当模板字段用()
    {
        string[] lines = WriteAndReadBody(
            FileOnly("[{Level:u3}] {Message:l} | id={Id}{NewLine}"),
            logger => logger.Info("player {Id} entered", 1001));

        Assert.Equal("[INF] player 1001 entered | id=1001", lines[0]);
    }

    [Fact]
    public void 自定义模板_模板里没有的属性渲染成空()
    {
        string[] lines = WriteAndReadBody(
            FileOnly("{Message:l}|{Missing}{NewLine}"),
            logger => logger.Info("hello"));

        Assert.Equal("hello|", lines[0]);
    }

    [Fact]
    public void 模板没带换行字段_日志连在一起不会自动换行()
    {
        // 不用 WriteAndReadBody：没有换行时整个文件只有一行，没法按行跳过框架自己写的启动行
        using (var factory = new LogFactory(FileOnly("{Message:l}")))
        {
            ILogger logger = factory.CreateLogger("Game.Lobby");
            logger.Info("first");
            logger.Info("second");
        }

        string[] lines = _dir.GetFiles("test-*.log")
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .SelectMany(f => File.ReadAllLines(f.FullName))
            .ToArray();
        Assert.Single(lines);
        Assert.EndsWith("firstsecond", lines[0]);
    }

    [Fact]
    public void 模板留空或全是空白_用默认格式()
    {
        string[] lines = WriteAndReadBody(FileOnly(" "), logger => logger.Info("hello"));

        Assert.Matches(
            @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[INF\] Game\.Lobby: hello$",
            lines[0]);
    }

    [Fact]
    public void 创建_模板里没有消息字段时抛出()
    {
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("only {Level:u3} here{NewLine}")));

        // 大小写不同不算：必须正好是 {Message}
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("{message}")));
    }
}
