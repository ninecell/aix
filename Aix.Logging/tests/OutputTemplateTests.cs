using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aix.Logging.Tests;

public sealed class OutputTemplateTests : LogTestBase
{
    // 写一条日志后读出文件的原始行；第一行是框架自己写的启动行，跳过
    private string[] WriteAndReadBody(TestOptions options, Action<ILogger> write)
    {
        using (var factory = new LogFactory(options))
        {
            write(factory.CreateLogger("Game.Lobby"));
        }

        return RawLines().Skip(1).ToArray();
    }

    [Fact]
    public void 自定义模板_整行按模板渲染()
    {
        var lines = WriteAndReadBody(
            FileOnly("{Timestamp:HH:mm:ss} [{Level:u3}] ({SourceContext}) {Message:l}{NewLine}{Exception}"),
            logger => logger.Error(new InvalidOperationException("boom"), "load failed"));

        Assert.Matches(@"^\d{2}:\d{2}:\d{2} \[ERR\] \(Game\.Lobby\) load failed$", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("System.InvalidOperationException: boom"));
    }

    [Fact]
    public void 自定义模板_消息里的参数名能直接当模板字段用()
    {
        var lines = WriteAndReadBody(
            FileOnly("[{Level:u3}] {Message:l} | id={Id}{NewLine}"),
            logger => logger.Info("player {Id} entered", 1001));

        Assert.Equal("[INF] player 1001 entered | id=1001", lines[0]);
    }

    [Fact]
    public void 自定义模板_模板里没有的属性渲染成空()
    {
        var lines = WriteAndReadBody(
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
            var logger = factory.CreateLogger("Game.Lobby");
            logger.Info("first");
            logger.Info("second");
        }

        var lines = RawLines();
        Assert.Single(lines);
        Assert.EndsWith("firstsecond", lines[0]);
    }

    [Fact]
    public void 模板留空或全是空白_直接抛出_不替默认格式兜底()
    {
        // 默认值归 LoggerSection 管；留空说明配置写错了，要默认格式就把 template 这行删掉
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("")));
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("   ")));
    }

    [Fact]
    public void 创建_模板里没有消息字段时抛出()
    {
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("only {Level:u3} here{NewLine}")));

        // 大小写不同不算：必须正好是 {Message}
        Assert.Throws<ArgumentException>(() => new LogFactory(FileOnly("{message}")));
    }
}
