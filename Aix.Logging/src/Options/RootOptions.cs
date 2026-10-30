namespace Aix.Logging.Options;

/// <summary>
/// 日志配置：哪些级别的日志要写、要不要输出到控制台、写不写文件、每行日志长什么样。
/// 配置文件里对应 [logging] 段，完整样本参见同目录的 logger.config.toml。
/// </summary>
public sealed record RootOptions
{
    /// <summary>
    /// 全默认配置：只输出到控制台、Info 及以上、不写文件、默认行格式。配置段没写时拿它兜底。
    /// 每次取都是新的一份，改它不影响别处；要定制就用 with 复制一份再改。
    /// </summary>
    public static RootOptions Default => new();

    /// <summary>日志级别：一个默认级别，加上按类别名单独指定的级别。</summary>
    public LevelOptions Level { get; init; } = new();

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
    public string Template { get; init; } = "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:l}{NewLine}{Exception}";

    /// <summary>文件输出设置；<see cref="FileOptions.Path"/> 为空时不写文件。</summary>
    public FileOptions File { get; init; } = new();
}
