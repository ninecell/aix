using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Serilog.Debugging;
using Serilog.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 按 <see cref="LoggingOptions"/> 建好控制台和文件输出的日志工厂，各组件和业务代码都从它拿 <see cref="ILogger"/> 写日志。
/// 每一路输出（控制台、文件）背后都是一条先进先出的队列加一个专用写入线程：写日志的调用只把日志放进队列，
/// 由写入线程按进队列的先后写出去。所以再多线程同时写同一个文件也不会写乱；同一个线程（或同一个 actor）
/// 写的日志、以及有先后因果的日志（A 写完再通知 B，B 再写），在文件里都保持先后顺序。
/// 队列满了，写日志的调用会一直等到有空位——宁可等，也不丢日志。唯一会丢日志的情况是文件写不进去（如磁盘满），
/// 这时会在标准错误输出上报告，并在恢复写入后先往文件里补一条说明，写明丢了多少条、丢在哪段时间。
/// 一个进程只建一个，最先创建、最后释放；释放时会把队列里剩下的日志全部写完再关闭文件，
/// 释放之后再写的日志会丢失（Serilog 会在标准错误输出上报告）。
/// </summary>
public sealed class LogFactory : ILoggerFactory
{
    private readonly SerilogLoggerFactory _factory;
    private readonly ConcurrentDictionary<string, ILogger> _loggers = new(StringComparer.Ordinal);

    /// <summary>按配置建好日志输出。配置了文件时会当场写入第一行，写不进去直接抛出异常。</summary>
    /// <param name="options">日志配置。</param>
    /// <exception cref="ArgumentException">配置值不合法，如文件大小上限小于 1 MB。</exception>
    /// <exception cref="IOException">配置了文件但写不进去：目录建不了、没有写权限、磁盘满等。</exception>
    public LogFactory(LoggingOptions options)
        : this(options, SerilogPipeline.QueueCapacity)
    {
    }

    internal LogFactory(LoggingOptions options, int queueCapacity)
    {
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        // Serilog 自己遇到问题时默认一声不吭（如释放后还有日志写进来、日志对象格式化出错），接到标准错误输出才看得见
        SelfLog.Enable(Console.Error);

        LogFileWriter? file = options.File.Path.Length == 0 ? null : OpenFile(options.File, SerilogPipeline.TemplateOf(options));
        try
        {
            _factory = new SerilogLoggerFactory(SerilogPipeline.CreateLogger(options, file, queueCapacity), dispose: true);
        }
        catch
        {
            file?.Dispose();
            throw;
        }
    }

    /// <summary>取一个按类别写日志的 <see cref="ILogger"/>；同一类别每次拿到的是同一个对象。</summary>
    /// <param name="categoryName">类别名，通常是写日志那个类型的全名；按它匹配单独指定的级别。</param>
    /// <returns>写日志用的 <see cref="ILogger"/>。</returns>
    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, static (name, factory) => factory.CreateLogger(name), _factory);

    /// <summary>不支持：日志写到哪里只由 <see cref="LoggingOptions"/> 决定，不能在运行中追加输出。</summary>
    /// <param name="provider">要追加的输出。</param>
    /// <exception cref="NotSupportedException">总是抛出。</exception>
    public void AddProvider(ILoggerProvider provider) =>
        throw new NotSupportedException("Log outputs are defined by LoggingOptions; adding logger providers is not supported.");

    /// <summary>把队列里剩下的日志全部写完，再关闭控制台和文件输出。</summary>
    public void Dispose() => _factory.Dispose();

    private static void Validate(LoggingOptions options)
    {
        if (options.File.MaxSizeMB < 1)
        {
            throw new ArgumentException(
                $"Log file size limit must be at least 1 MB, but was {options.File.MaxSizeMB}", nameof(options));
        }
        if (options.File.RetainDays < 1)
        {
            throw new ArgumentException(
                $"Log file retention must be at least 1 day, but was {options.File.RetainDays}", nameof(options));
        }

        // 模板里没有消息字段会把日志内容静默弄丢，启动时就拦下；{Message:l} 这样带格式的也算，全是空白等于没配
        if (!string.IsNullOrWhiteSpace(options.OutputTemplate)
            && !options.OutputTemplate.Contains("{Message}") && !options.OutputTemplate.Contains("{Message:"))
        {
            throw new ArgumentException(
                $"Output template must contain {{Message}} (case-sensitive), but was: {options.OutputTemplate}",
                nameof(options));
        }
    }

    private static LogFileWriter OpenFile(LogFileOptions options, string outputTemplate)
    {
        var writer = new LogFileWriter(
            options.Path, () => SerilogPipeline.CreateFileSink(options, outputTemplate), TimeProvider.System, Console.Error);
        writer.Start();
        return writer;
    }
}
