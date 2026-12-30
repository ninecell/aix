using System.Globalization;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Aix.Serilog;

/// <summary>
/// 把日志写入文件，并在写入失败时记录和报告丢失的日志条数。
/// 说明：因写入失败关闭文件后，至少等待一秒才为后续日志尝试重开。恢复后先写丢失说明，不重写已丢失的日志。
/// 注意：在线程启动前调用 <see cref="Start"/>，之后只由文件写入线程使用，不支持并发写入。
/// </summary>
internal sealed class FileWriter : ILogEventSink, ILoggingFailureListener, IDisposable
{
    // 文件写入失败后，再次尝试打开文件的最短间隔。
    // 说明：每条日志都尝试重开文件会拖慢写入，导致队列积满。
    private static readonly TimeSpan ReopenDelay = TimeSpan.FromSeconds(1);

    // 启动记录和丢失说明使用的日志类别。
    private const string Category = "Aix.Logging";
    // 丢失说明中起止时间的格式，与默认日志行首的时间格式一致。
    private const string TimeFormat = "yyyy.MMdd.HHmm.ssfff";

    private static readonly MessageTemplateParser Parser = new();
    // 记录进程开始写日志的消息模板。
    private static readonly MessageTemplate StartedTemplate = Parser.Parse("Logging started in process {ProcessId}");

    // 记录丢失条数、起止时间和失败原因的消息模板。
    private static readonly MessageTemplate LostTemplate = Parser.Parse(
        "{LostCount} log events could not be written to the log file between {FirstLostAt} and {LastLostAt}: {Error}");

    private readonly string _path;
    // 创建文件写入器的方法，首次打开和故障恢复时都会调用。
    private readonly Func<ILogEventSink> _openFile;
    // 提供计算重试时间和生成启动记录、丢失说明所用的时钟。
    private readonly TimeProvider _time;
    // 文件写入失败时报告错误的输出流。
    private readonly TextWriter _errors;

    // 当前使用的文件写入器，尚未打开或已关闭时为 null。
    private ILogEventSink? _file;
    // 下次允许尝试打开文件的时间。
    private DateTimeOffset _reopenAt;

    // 本次写入失败的原因，来自写入异常或 Serilog 的失败通知。
    private string? _failure;
    // 本次写入失败时的原始异常，用于说明启动失败的原因。
    private Exception? _failureException;

    // 尚未写入丢失说明的日志条数。
    private long _lostCount;
    // 本次故障中第一条丢失日志的时间。
    private DateTimeOffset _firstLostAt;
    // 本次故障中最后一条丢失日志的时间。
    private DateTimeOffset _lastLostAt;
    // 最近一次文件写入失败的原因，重新打开文件后仍需写入丢失说明。
    private string _lastFailure = "";

    /// <summary>创建文件输出；此时还不打开文件。</summary>
    /// <param name="path">日志文件路径，只用于报告。</param>
    /// <param name="openFile">创建文件写入器的方法，写入失败后重试时会再次调用。</param>
    /// <param name="time">用于计算重试时间和生成启动记录、丢失说明的时钟。丢失的起止时间取自日志本身。</param>
    /// <param name="errors">接收故障和恢复消息的输出流，通常为标准错误输出。</param>
    public FileWriter(string path, Func<ILogEventSink> openFile, TimeProvider time, TextWriter errors)
    {
        _path = path;
        _openFile = openFile;
        _time = time;
        _errors = errors;
    }

    /// <summary>
    /// 写入启动记录，确认日志文件可写。
    /// 注意：写入失败时立即抛出异常，避免启动后才发现无法记录日志。
    /// </summary>
    /// <exception cref="IOException">无法写入启动记录。</exception>
    public void Start()
    {
        var started = CreateEvent(LogEventLevel.Information, StartedTemplate,
            new LogEventProperty("ProcessId", new ScalarValue(Environment.ProcessId)));
        if (!TryWrite(started))
            throw new IOException($"Cannot write log file \"{_path}\": {_lastFailure}", _failureException);
    }

    /// <summary>
    /// 写入一条日志。写入失败或尚未到重试时间时，计为丢失，不再排队重试。
    /// 注意：创建文件写入器时的异常直接向外抛出，本条日志不计入丢失统计。
    /// </summary>
    /// <param name="logEvent">要写的日志。</param>
    public void Emit(LogEvent logEvent)
    {
        if (_lostCount > 0 && !TryWriteLostNotice())
        {
            CountLost(logEvent);
            return;
        }

        if (!TryWrite(logEvent)) CountLost(logEvent);
    }

    /// <summary>关闭日志文件。
    /// 说明：关闭前立即尝试补写尚未记录的丢失说明，失败时向错误输出报告丢失条数。</summary>
    public void Dispose()
    {
        if (_lostCount > 0)
        {
            _reopenAt = DateTimeOffset.MinValue;
            if (!TryWriteLostNotice())
                _errors.WriteLine(
                    $"Aix.Logging: {_lostCount} log events could not be written to log file \"{_path}\" before it was closed.");
        }

        CloseFile();
    }

    // 记录 Serilog 报告的日志写入失败原因。
    void ILoggingFailureListener.OnLoggingFailed(
        object sender, LoggingFailureKind kind, string message, IReadOnlyCollection<LogEvent>? events,
        Exception? exception)
    {
        // 切换文件或清理旧文件失败也会触发通知，但没有关联日志时不代表日志丢失。
        if (events is { Count: > 0 })
        {
            _failure = exception?.Message ?? message;
            _failureException = exception;
        }
    }

    // 尝试写入一条日志，写入失败或尚未到重试时间时返回 false。
    // 注意：创建文件写入器时抛出的异常不会转换成 false。
    private bool TryWrite(LogEvent logEvent)
    {
        if (_file is null)
        {
            if (_time.GetUtcNow() < _reopenAt) return false;
            _file = _openFile();
            if (_file is ISetLoggingFailureListener target) target.SetFailureListener(this);
        }

        _failure = null;
        _failureException = null;
        try
        {
            _file.Emit(logEvent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 其他异常可能只影响当前日志，应交给后台队列报告，避免误关文件。
            _failure = e.Message;
            _failureException = e;
        }

        if (_failure is null) return true;
        _lastFailure = _failure;
        CloseFile();
        return false;
    }

    // 尝试补写丢失说明，写入成功后清零计数并返回 true。
    private bool TryWriteLostNotice()
    {
        var notice = CreateEvent(LogEventLevel.Warning, LostTemplate,
            new LogEventProperty("LostCount", new ScalarValue(_lostCount)),
            new LogEventProperty("FirstLostAt",
                new ScalarValue(_firstLostAt.ToString(TimeFormat, CultureInfo.InvariantCulture))),
            new LogEventProperty("LastLostAt",
                new ScalarValue(_lastLostAt.ToString(TimeFormat, CultureInfo.InvariantCulture))),
            new LogEventProperty("Error", new ScalarValue(_lastFailure)));
        if (!TryWrite(notice)) return false;
        _errors.WriteLine(
            $"Aix.Logging: log file \"{_path}\" can be written again; {_lostCount} log events were lost.");
        _lostCount = 0;
        return true;
    }

    // 累计丢失条数和起止时间，只在首次丢失时报告故障。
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

    // 关闭当前文件并设置下次允许重开的时间。
    private void CloseFile()
    {
        try
        {
            (_file as IDisposable)?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 关闭时刷新缓冲区可能再次遇到同一故障，不应因此中断后续重试。
        }

        _file = null;
        _reopenAt = _time.GetUtcNow() + ReopenDelay;
    }

    // 返回一条用于记录启动或日志丢失情况的日志事件。
    private LogEvent CreateEvent(LogEventLevel level, MessageTemplate template, params LogEventProperty[] properties)
    {
        // 这些记录不经过 ILogger，需要显式指定类别才能与其他日志使用相同的格式。
        var all = new List<LogEventProperty>(properties.Length + 1) { new("SourceContext", new ScalarValue(Category)) };
        all.AddRange(properties);
        return new LogEvent(_time.GetLocalNow(), level, null, template, all);
    }
}
