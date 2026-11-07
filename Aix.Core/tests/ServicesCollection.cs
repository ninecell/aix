using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Xunit;

namespace Aix.Core.Tests;

// 要真起服务的测试类都标 [Collection(ServicesCollection.Name)]:
// 起服务时 Runtime 要拿 logger, 而 Logger 是整个进程共用一份、只能 Config 一次。
// 同一个集合里的测试类排队跑, Logger 由 LoggerFixture 统一 Config 一次、全部跑完再 Dispose
[CollectionDefinition(Name)]
public sealed class ServicesCollection : ICollectionFixture<LoggerFixture>
{
    public const string Name = "Services";
}

// ILoggerOptions 的测试桩(生产的实现是 Aix.Hosting 的 LoggerSection, 测试工程不引 Hosting):
// 不写控制台 + 最小合法模板
internal sealed record TestOptions : ILoggerOptions
{
    public Dictionary<string, Level> Level { get; init; } = [];

    public bool Console { get; init; }

    public string Template { get; init; } = "{Message:l}{NewLine}";

    public FileOptions File { get; init; } = new();
}

public sealed class LoggerFixture : IDisposable
{
    public LoggerFixture()
    {
        Logger.Config(new TestOptions());
    }

    public void Dispose()
    {
        Logger.Dispose();
    }
}
