using Aix.Logging;
using FileOptions = Aix.Logging.Options.FileOptions;
using Xunit;

namespace Aix.Serilog.Tests.Logging;

public sealed partial class SerilogProviderTests
{
    [Fact]
    public void 滚动_单个文件写满上限后换新文件接着写_一条不丢()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 这些日志约占 1.5 兆字节，足以触发大小限制。首行是启动记录，不参与日志序号比较。
        LoggerFactory.Dispose();
        UseSerilog(FileOnly(maxSizeMB: 1));
        try
        {
            var logger = LoggerFactory.Create("Roll");
            for (var seq = 0; seq < count; seq++) logger.Info("{Seq} {Padding}", seq, padding);
        }
        finally
        {
            LoggerFactory.Dispose();
        }

        Assert.True(Files().Length >= 2);
        var written = ReadLines().Skip(1).Select(line => int.Parse(Message(line).Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(0, count), written);
    }

    [Fact]
    public void 滚动_不配大小上限_只按天换文件()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 使用与设置大小上限时相同的数据量，排除日志太少而没有换文件的情况。
        LoggerFactory.Dispose();
        UseSerilog(FileOnly());
        try
        {
            var logger = LoggerFactory.Create("Roll");
            for (var seq = 0; seq < count; seq++) logger.Info("{Seq} {Padding}", seq, padding);
        }
        finally
        {
            LoggerFactory.Dispose();
        }

        Assert.Single(Files());
        var written = ReadLines().Skip(1).Select(line => int.Parse(Message(line).Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(0, count), written);
    }

    [Fact]
    public void 创建_文件写不进去时直接抛出()
    {
        // 用普通文件占用目录路径，保证创建日志目录时失败。
        var blocker = Path.Combine(_dir.FullName, "blocker");
        File.WriteAllText(blocker, "");
        var options = TestOptions.Default with
        {
            Console = false,
            File = new FileOptions { Path = Path.Combine(blocker, "logs", "test-.log") }
        };

        LoggerFactory.Dispose();
        var e = Assert.Throws<IOException>(() => UseSerilog(options));
        Assert.StartsWith("Cannot write log file", e.Message);
    }
}
