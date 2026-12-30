using System.Globalization;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Serilog;
using Serilog.Configuration;
using Serilog.Core;

namespace Aix.Serilog;

/// <summary>
/// 根据日志配置创建 Serilog 的控制台和文件输出。
/// 说明：两种输出各有独立的队列和写入线程，按入队顺序写入。
/// </summary>
internal static class SerilogPipeline
{
    /// <summary>
    /// 每个输出队列默认能容纳的日志条数。
    /// 注意：队列已满时，写日志的调用会等待空位，不会因队列已满而丢弃日志。
    /// </summary>
    public const int QueueCapacity = 10_000;

    /// <summary>创建 Serilog 日志记录器，将日志分别送入已启用的控制台和文件输出队列。
    /// 说明：这里接受所有级别，最低级别由 LoggerFactory 创建的记录器检查。</summary>
    /// <param name="options">日志配置。</param>
    /// <param name="file">文件输出；为 null 表示不写文件。</param>
    /// <param name="queueCapacity">每路输出的队列容量。</param>
    /// <returns>释放时会等待队列中的日志处理完毕并关闭输出的日志记录器。</returns>
    public static Logger CreateLogger(ILoggerOptions options, FileWriter? file, int queueCapacity)
    {
        var config = new LoggerConfiguration()
            .MinimumLevel.Verbose();

        // 异步输出默认会在队列满时丢弃日志，因此必须启用 blockWhenFull。
        // 只捕获模板字符串，避免输出对象长期持有整份配置。
        var template = options.Template;
        if (options.Console)
            config.WriteTo.Async(
                to => to.Console(outputTemplate: template, formatProvider: CultureInfo.InvariantCulture),
                queueCapacity,
                true);
        if (file is not null) config.WriteTo.Async(to => to.Sink(file), queueCapacity, true);
        return config.CreateLogger();
    }

    /// <summary>创建按天更换文件的日志写入器。
    /// 说明：首次写入时才打开文件。设置大小上限后，文件写满也会换新文件。</summary>
    /// <param name="options">文件输出设置。</param>
    /// <param name="outputTemplate">每行日志的格式。</param>
    /// <returns>文件写入器。</returns>
    public static ILogEventSink CreateFileSink(FileOptions options, string outputTemplate)
    {
        long? sizeLimitBytes = options.MaxSizeMB is int mb ? mb * 1024L * 1024L : null;
        return LoggerSinkConfiguration.CreateSink(to => to.File(
            options.Path,
            outputTemplate: outputTemplate,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            // 取消默认的文件大小和保留数量限制，避免写满后停写或按文件数提前删除旧日志。
            fileSizeLimitBytes: sizeLimitBytes,
            rollOnFileSizeLimit: sizeLimitBytes is not null,
            retainedFileCountLimit: null,
            retainedFileTimeLimit: options.RetainDays is int days ? TimeSpan.FromDays(days) : null));
    }
}
