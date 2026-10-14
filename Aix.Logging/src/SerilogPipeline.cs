using System.Globalization;
using Serilog;
using Serilog.Configuration;
using Serilog.Core;

namespace Aix.Logging;

/// <summary>
/// 把 <see cref="LoggingOptions"/> 翻译成 Serilog 的配置：控制台输出、文件输出。
/// 每一路输出各自包一层后台队列，由各自的专用线程按进队列的先后写出去。
/// </summary>
internal static class SerilogPipeline
{
    /// <summary>
    /// 每行日志的格式：本地时间（到毫秒）、三个字母的级别、类别名、消息；有异常时堆栈另起行跟在后面。
    /// 消息里的参数按普通文本写出：字符串不加引号，枚举、时间等也不会被写成带引号的 JSON 字符串。
    /// </summary>
    public const string LineFormat =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    /// <summary>
    /// 每路输出的队列容量。队列满了写日志的调用会等待，所以它不决定丢不丢日志，
    /// 只限制写入跟不上时内存里最多积压多少条。
    /// </summary>
    public const int QueueCapacity = 10_000;

    /// <summary>按配置建出 Serilog 日志管道。级别不在这里管：所有级别都放行，由 GatedLogger 在前面拦。</summary>
    /// <param name="options">日志配置。</param>
    /// <param name="file">文件输出；为 null 表示不写文件。</param>
    /// <param name="queueCapacity">每路输出的队列容量。</param>
    /// <returns>建好的 Serilog 日志对象，释放它会写完队列里剩下的日志并关闭输出。</returns>
    public static Logger CreateLogger(LoggingOptions options, LogFileWriter? file, int queueCapacity)
    {
        string template = TemplateOf(options);
        var config = new LoggerConfiguration()
            .MinimumLevel.Verbose();

        // 控制台和文件各一条队列、各一个写入线程，控制台输出慢不会拖住文件写入。
        // blockWhenFull 必须为 true：Serilog.Sinks.Async 默认在队列满时直接丢弃日志
        if (options.Console)
        {
            config.WriteTo.Async(
                to => to.Console(outputTemplate: template, formatProvider: CultureInfo.InvariantCulture),
                bufferSize: queueCapacity,
                blockWhenFull: true);
        }
        if (file is not null)
        {
            config.WriteTo.Async(to => to.Sink(file), bufferSize: queueCapacity, blockWhenFull: true);
        }
        return config.CreateLogger();
    }

    /// <summary>新建一个按天、按大小（配了的话）换文件的 Serilog 文件写入器；它在第一次写入时才真正打开文件。</summary>
    /// <param name="options">文件输出设置。</param>
    /// <param name="outputTemplate">每行日志的格式。</param>
    /// <returns>文件写入器。</returns>
    public static ILogEventSink CreateFileSink(LogFileOptions options, string outputTemplate)
    {
        // 不配 maxSizeMB 就不限大小，只按天换
        long? sizeLimitBytes = options.MaxSizeMB is int mb ? mb * 1024L * 1024L : null;
        return LoggerSinkConfiguration.CreateSink(to => to.File(
            options.Path,
            outputTemplate: outputTemplate,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            // 以下改掉的都是会丢日志的默认值：默认写满 1 GB 就停写到第二天、默认只留最近 31 个文件
            fileSizeLimitBytes: sizeLimitBytes,
            rollOnFileSizeLimit: sizeLimitBytes is not null,
            retainedFileCountLimit: null,
            retainedFileTimeLimit: options.RetainDays is int days ? TimeSpan.FromDays(days) : null));
    }

    /// <summary>配置留空时用默认行格式。</summary>
    internal static string TemplateOf(LoggingOptions options) =>
        string.IsNullOrWhiteSpace(options.Template) ? LineFormat : options.Template;
}
