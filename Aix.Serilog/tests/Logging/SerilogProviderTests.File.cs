using Aix.Logging;
using FileOptions = Aix.Logging.Options.FileOptions;
using Xunit;

namespace Aix.Serilog.Tests.Logging;

// Serilog 文件输出的行为：滚动切分、启动时文件写不进去
public sealed partial class SerilogProviderTests
{
    [Fact]
    public void 滚动_单个文件写满上限后换新文件接着写_一条不丢()
    {
        const int count = 1500;
        string padding = new('x', 1000);

        // 每条约 1 KB，共约 1.5 MB，超过 1 MB 上限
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

        // 每条约 1 KB，共约 1.5 MB；不配上限时全部进当天同一个文件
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
        // 同名文件挡住，日志目录建不出来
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
