using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using Xunit;

namespace Aix.Serilog.Tests.Logging;

// 模拟文件故障和恢复，检查重试时间、丢失计数和故障报告。
public sealed class FileWriterTests
{
    private static readonly MessageTemplateParser Parser = new();
    private static readonly DateTimeOffset T0 = new(2026, 10, 13, 12, 0, 0, TimeSpan.Zero);

    /// <summary>模拟可切换到磁盘已满状态的文件存储，记录打开次数和成功写入的日志。</summary>
    private sealed class FakeDisk
    {
        public bool Full;
        public int OpenCount;
        public readonly List<LogEvent> Written = [];

        public ILogEventSink Open()
        {
            OpenCount++;
            return new FakeFile(this);
        }
    }

    private sealed class FakeFile(FakeDisk disk) : ILogEventSink
    {
        public void Emit(LogEvent logEvent)
        {
            if (disk.Full) throw new IOException("There is not enough space on the disk.");
            if (logEvent.MessageTemplate.Text == "poison") throw new InvalidOperationException("formatting failed");
            disk.Written.Add(logEvent);
        }
    }

    /// <summary>模拟文件无法打开时的失败通知，不直接抛出异常。</summary>
    private sealed class UnopenableFile : ILogEventSink, ISetLoggingFailureListener
    {
        private ILoggingFailureListener? _listener;

        public void SetFailureListener(ILoggingFailureListener failureListener)
        {
            _listener = failureListener;
        }

        public void Emit(LogEvent logEvent)
        {
            // FileWriter 会在首次写入前注册监听器，两次通知都使用该监听器。
            _listener!.OnLoggingFailed(this, LoggingFailureKind.Temporary, "file is locked, trying the next one", null,
                null);
            _listener!.OnLoggingFailed(this, LoggingFailureKind.Permanent,
                "the target file could not be opened or created", [logEvent], null);
        }
    }

    // 提供可手动调整的时钟，测试重试间隔时不必实际等待。
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now = T0;

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }

    // 返回时间为 T0 加指定秒数的测试日志。
    private static LogEvent Event(string text, int second = 0)
    {
        return new LogEvent(T0.AddSeconds(second), LogEventLevel.Information, null, Parser.Parse(text), []);
    }

    private static object? Property(LogEvent logEvent, string name)
    {
        return ((ScalarValue)logEvent.Properties[name]).Value;
    }

    [Fact]
    public void 写不进去_记为丢失且每秒最多重开一次_恢复后先补写说明再接着写()
    {
        var disk = new FakeDisk();
        var time = new ManualTime();
        var errors = new StringWriter();
        var writer = new FileWriter("app.log", disk.Open, time, errors);
        writer.Start();
        writer.Emit(Event("before"));

        // 只改变日志时间戳，不推进重试时钟，验证丢失时间与重开文件的时机相互独立。
        disk.Full = true;
        writer.Emit(Event("lost 1", 1));
        writer.Emit(Event("lost 2", 2));
        Assert.Equal(1, disk.OpenCount);

        time.Now += TimeSpan.FromSeconds(1);
        writer.Emit(Event("lost 3", 3));
        Assert.Equal(2, disk.OpenCount);

        disk.Full = false;
        time.Now += TimeSpan.FromSeconds(1);
        writer.Emit(Event("after"));

        Assert.Equal(4, disk.Written.Count);
        Assert.Equal("Logging started in process {ProcessId}", disk.Written[0].MessageTemplate.Text);
        Assert.Equal("before", disk.Written[1].MessageTemplate.Text);
        Assert.Equal("after", disk.Written[3].MessageTemplate.Text);

        var notice = disk.Written[2];
        Assert.Equal(LogEventLevel.Warning, notice.Level);
        Assert.Equal("Aix.Logging", Property(notice, "SourceContext"));
        Assert.Equal(3L, Property(notice, "LostCount"));
        Assert.Equal("2026.1013.1200.01000", Property(notice, "FirstLostAt"));
        Assert.Equal("2026.1013.1200.03000", Property(notice, "LastLostAt"));
        Assert.Equal("There is not enough space on the disk.", Property(notice, "Error"));

        var reported = errors.ToString();
        Assert.Contains("cannot write log file \"app.log\"", reported);
        Assert.Contains("3 log events were lost", reported);
    }

    [Fact]
    public void 打不开文件_经失败通知报上来的也算丢失_不带日志的通知不算()
    {
        var errors = new StringWriter();
        var writer = new FileWriter("app.log", () => new UnopenableFile(), new ManualTime(), errors);

        var e = Assert.Throws<IOException>(writer.Start);
        Assert.Contains("the target file could not be opened or created", e.Message);
        Assert.Equal("", errors.ToString());

        writer.Emit(Event("lost"));
        Assert.Contains("cannot write log file", errors.ToString());
    }

    [Fact]
    public void 不是文件故障的异常_原样抛出_不关闭文件()
    {
        var disk = new FakeDisk();
        var writer = new FileWriter("app.log", disk.Open, new ManualTime(), new StringWriter());
        writer.Start();

        Assert.Throws<InvalidOperationException>(() => writer.Emit(Event("poison")));
        writer.Emit(Event("next"));

        Assert.Equal(1, disk.OpenCount);
        Assert.Equal("next", disk.Written[^1].MessageTemplate.Text);
    }

    [Fact]
    public void 关闭时还有丢失_不等重开间隔再补写一次说明()
    {
        var disk = new FakeDisk();
        var writer = new FileWriter("app.log", disk.Open, new ManualTime(), new StringWriter());
        writer.Start();
        disk.Full = true;
        writer.Emit(Event("lost"));

        disk.Full = false;
        writer.Dispose();

        Assert.Equal(1L, Property(disk.Written[^1], "LostCount"));
    }

    [Fact]
    public void 关闭时仍写不进去_报告到标准错误输出()
    {
        var disk = new FakeDisk();
        var errors = new StringWriter();
        var writer = new FileWriter("app.log", disk.Open, new ManualTime(), errors);
        writer.Start();
        disk.Full = true;
        writer.Emit(Event("lost 1"));
        writer.Emit(Event("lost 2"));

        writer.Dispose();

        Assert.Contains("2 log events could not be written to log file \"app.log\" before it was closed",
            errors.ToString());
    }
}
