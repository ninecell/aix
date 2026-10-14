namespace Aix.Logging;

/// <summary>
/// 日志配置：哪些级别的日志要写、要不要输出到控制台、写不写文件、每行日志长什么样。
/// 配置文件里对应 [logging] 段，例如：
/// <code>
/// [logging]
/// console = true
/// outputTemplate = "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:l}{NewLine}{Exception}"
///
/// [logging.level]
/// default = "information"
/// "Proto" = "warning"
///
/// [logging.file]
/// path = "logs/game-.log"
/// retainDays = 30
/// </code>
/// 什么都不配时：Information 及以上的日志输出到控制台，不写文件，用默认行格式。
/// </summary>
public sealed record LoggingOptions
{
    /// <summary>日志级别：一个默认级别，加上按类别名单独指定的级别。</summary>
    public LogLevelOptions Level { get; init; } = new();

    /// <summary>是否输出到控制台（标准输出）。默认输出。</summary>
    public bool Console { get; init; } = true;

    /// <summary>
    /// 自定义每行日志的格式（控制台与文件共用一个）；留空或全是空白用默认格式。
    /// 模板是带 {字段名} 占位符的文本，可用字段：{Timestamp:格式}（C# 日期格式串，如 HH:mm:ss.fff 毫秒、
    /// HH:mm:ss.ffffff 微秒，加 zzz 带时区）、{Level:u3}（三个字母的级别）、{SourceContext}（类别名）、
    /// {Message:l}（消息）、{Exception}（异常堆栈）、{NewLine}（换行）；
    /// 其他名字引用的是这条日志自带的事件属性（来自消息模板里的参数名），没有就渲染成空。
    /// 模板里必须包含 {Message}（区分大小写，{Message:l} 这样带格式的也算），否则启动时直接报错；
    /// 结尾要自己带 {NewLine}，控制台和文件都不会自动换行。
    /// </summary>
    public string OutputTemplate { get; init; } = "";

    /// <summary>文件输出设置；<see cref="LogFileOptions.Path"/> 为空时不写文件。</summary>
    public LogFileOptions File { get; init; } = new();
}
