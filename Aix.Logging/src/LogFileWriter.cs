using System.Globalization;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Aix.Logging;

/// <summary>
/// 文件输出的最后一环：把日志交给 Serilog 的文件写入器写进文件，并负责文件写不进去时的处理——
/// 记下丢了多少条、在标准错误输出上报告、每隔一秒重开一次文件；恢复后先补写一条"丢了多少条"的说明，再接着写。
/// 每条日志写完都立刻交给操作系统，不在进程里攒着，所以进程崩溃时已经写出的日志不会丢。
/// 只由文件输出的写入线程调用（<see cref="Start"/> 在写入线程启动之前调用），所以内部状态不加锁。
/// </summary>
internal sealed class LogFileWriter : ILogEventSink, ILoggingFailureListener, IDisposable
{
    // 文件打不开时 Serilog 自己要隔 30 分钟才重试；这里改成扔掉旧写入器重建，最多隔 1 秒，磁盘腾出空间后很快恢复。
    // 也不能每条日志都重试：开文件比写一行慢得多，写入线程被拖慢后队列会满，所有写日志的调用都得跟着等
    private static readonly TimeSpan ReopenDelay = TimeSpan.FromSeconds(1);

    private const string Category = "Aix.Logging";
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff zzz";

    private static readonly MessageTemplateParser Parser = new();
    private static readonly MessageTemplate StartedTemplate = Parser.Parse("Logging started in process {ProcessId}");
    private static readonly MessageTemplate LostTemplate = Parser.Parse(
        "{LostCount} log events could not be written to the log file between {FirstLostAt} and {LastLostAt}: {Error}");

    private readonly string _path;
    private readonly Func<ILogEventSink> _openFile;
    private readonly TimeProvider _time;
    private readonly TextWriter _errors;

    private ILogEventSink? _file;
    private DateTimeOffset _reopenAt;

    // 当前这次写入的失败原因：写入时抛出的异常，或 Serilog 文件写入器经失败通知报上来的原因
    private string? _failure;
    private Exception? _failureException;

    private long _lostCount;
    private DateTimeOffset _firstLostAt;
    private DateTimeOffset _lastLostAt;
    private string _lastFailure = "";

    /// <summary>创建文件输出；此时还不打开文件。</summary>
    /// <param name="path">日志文件路径，只用于报告。</param>
    /// <param name="openFile">新建 Serilog 文件写入器；出故障后会扔掉旧的、重新调用它。</param>
    /// <param name="time">时钟，用来控制重开间隔、给补写的说明打时间。</param>
    /// <param name="errors">报告写入故障的地方，通常是标准错误输出。</param>
    public LogFileWriter(string path, Func<ILogEventSink> openFile, TimeProvider time, TextWriter errors)
    {
        _path = path;
        _openFile = openFile;
        _time = time;
        _errors = errors;
    }

    /// <summary>
    /// 写入第一行"进程开始写日志"，顺带确认文件写得进去；写不进去直接抛出，
    /// 让进程在启动时就失败，而不是带着丢日志的状态跑下去。
    /// </summary>
    /// <exception cref="IOException">文件写不进去。</exception>
    public void Start()
    {
        LogEvent started = CreateEvent(LogEventLevel.Information, StartedTemplate,
            new LogEventProperty("ProcessId", new ScalarValue(Environment.ProcessId)));
        if (!TryWrite(started))
        {
            throw new IOException($"Cannot write log file \"{_path}\": {_lastFailure}", _failureException);
        }
    }

    /// <summary>写一条日志。文件写不进去时把它记为丢失，不抛异常。</summary>
    /// <param name="logEvent">要写的日志。</param>
    public void Emit(LogEvent logEvent)
    {
        if (_lostCount > 0 && !TryWriteLostNotice())
        {
            CountLost(logEvent);
            return;
        }
        if (!TryWrite(logEvent))
        {
            CountLost(logEvent);
        }
    }

    /// <summary>关闭文件。还有没补写说明的丢失时，先不等重开间隔再试一次，仍写不进去就报告到标准错误输出。</summary>
    public void Dispose()
    {
        if (_lostCount > 0)
        {
            _reopenAt = DateTimeOffset.MinValue;
            if (!TryWriteLostNotice())
            {
                _errors.WriteLine(
                    $"Aix.Logging: {_lostCount} log events could not be written to log file \"{_path}\" before it was closed.");
            }
        }
        CloseFile();
    }

    void ILoggingFailureListener.OnLoggingFailed(
        object sender, LoggingFailureKind kind, string message, IReadOnlyCollection<LogEvent>? events, Exception? exception)
    {
        // 不带日志的通知不代表丢了日志（文件被别的进程占用而改写下一个序号的文件、清理旧文件失败），不算写入失败
        if (events is { Count: > 0 })
        {
            _failure = exception?.Message ?? message;
            _failureException = exception;
        }
    }

    private bool TryWrite(LogEvent logEvent)
    {
        if (_file is null)
        {
            if (_time.GetUtcNow() < _reopenAt)
            {
                return false;
            }
            _file = _openFile();
            if (_file is ISetLoggingFailureListener target)
            {
                target.SetFailureListener(this);
            }
        }

        _failure = null;
        _failureException = null;
        try
        {
            _file.Emit(logEvent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 只有读写文件的异常算文件故障；其它异常是这条日志自身的问题，原样抛给后台队列，由它报告到标准错误输出
            _failure = e.Message;
            _failureException = e;
        }
        if (_failure is null)
        {
            return true;
        }
        _lastFailure = _failure;
        CloseFile();
        return false;
    }

    private bool TryWriteLostNotice()
    {
        LogEvent notice = CreateEvent(LogEventLevel.Warning, LostTemplate,
            new LogEventProperty("LostCount", new ScalarValue(_lostCount)),
            new LogEventProperty("FirstLostAt", new ScalarValue(_firstLostAt.ToString(TimeFormat, CultureInfo.InvariantCulture))),
            new LogEventProperty("LastLostAt", new ScalarValue(_lastLostAt.ToString(TimeFormat, CultureInfo.InvariantCulture))),
            new LogEventProperty("Error", new ScalarValue(_lastFailure)));
        if (!TryWrite(notice))
        {
            return false;
        }
        _errors.WriteLine($"Aix.Logging: log file \"{_path}\" can be written again; {_lostCount} log events were lost.");
        _lostCount = 0;
        return true;
    }

    private void CountLost(LogEvent logEvent)
    {
        if (_lostCount == 0)
        {
            _firstLostAt = logEvent.Timestamp;
            _errors.WriteLine(
                $"Aix.Logging: cannot write log file \"{_path}\": {_lastFailure}. Log events are lost until the file can be written again.");
        }
        _lostCount++;
        _lastLostAt = logEvent.Timestamp;
    }

    private void CloseFile()
    {
        try
        {
            (_file as IDisposable)?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 关闭时会把没写出去的内容再写一次，碰到的还是同一个故障；文件句柄照样会释放
        }
        _file = null;
        _reopenAt = _time.GetUtcNow() + ReopenDelay;
    }

    private LogEvent CreateEvent(LogEventLevel level, MessageTemplate template, params LogEventProperty[] properties)
    {
        // 这几行不经过 ILogger，类别名要自己带上，格式才和其它行一致
        var all = new List<LogEventProperty>(properties.Length + 1) { new("SourceContext", new ScalarValue(Category)) };
        all.AddRange(properties);
        return new LogEvent(_time.GetLocalNow(), level, exception: null, template, all);
    }
}
