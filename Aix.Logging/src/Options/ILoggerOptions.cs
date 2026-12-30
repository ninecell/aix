namespace Aix.Logging.Options;

/// <summary>
/// 指定要记录的日志级别、输出位置和每条日志的格式。
/// </summary>
public interface ILoggerOptions
{
    /// <summary>
    /// 指定各类别的最低日志级别。
    /// 说明：类别名不区分大小写，按点号分段匹配，最长的前缀优先。没有匹配项时使用 default，未设置则用 Info。
    /// 注意：可以用 None 关闭指定类别的日志，但不能将 default 设为 None。
    /// </summary>
    Dictionary<string, Level> Level { get; }

    /// <summary>是否输出到控制台（标准输出）。</summary>
    bool Console { get; }

    /// <summary>
    /// 控制台和文件共用的日志输出格式。
    /// 注意：模板不能为空或全是空白，且必须包含区分大小写的 {Message}，也可以写成 {Message:l} 或 {Message,-20}。
    /// 说明：要使用默认格式，请指定 <see cref="LoggerFactory.DefaultTemplate" />。自定义格式需要换行时，请写入 {NewLine}。
    /// </summary>
    string Template { get; }

    /// <summary>文件输出设置，<see cref="FileOptions.Path" /> 为空时不写文件。
    /// 注意：内置控制台不支持文件输出，指定路径时必须提供支持写文件的输出实现。</summary>
    FileOptions File { get; }
}
