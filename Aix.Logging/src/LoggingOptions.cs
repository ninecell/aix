namespace Aix.Logging;

/// <summary>
/// 日志配置：哪些级别的日志要写、要不要输出到控制台、写不写文件。
/// 配置文件里对应 [logging] 段，例如：
/// <code>
/// [logging]
/// console = true
///
/// [logging.level]
/// default = "information"
/// "Proto" = "warning"
///
/// [logging.file]
/// path = "logs/game-.log"
/// retainDays = 30
/// </code>
/// 什么都不配时：Information 及以上的日志输出到控制台，不写文件。
/// </summary>
public sealed record LoggingOptions
{
    /// <summary>日志级别：一个默认级别，加上按类别名单独指定的级别。</summary>
    public LogLevelOptions Level { get; init; } = new();

    /// <summary>是否输出到控制台（标准输出）。默认输出。</summary>
    public bool Console { get; init; } = true;

    /// <summary>文件输出设置；<see cref="LogFileOptions.Path"/> 为空时不写文件。</summary>
    public LogFileOptions File { get; init; } = new();
}
