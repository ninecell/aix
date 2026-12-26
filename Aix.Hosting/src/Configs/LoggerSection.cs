using Aix.Conf;
using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;

namespace Aix.Hosting.Configs;

// 定义 [logging] 段中的日志级别、输出位置和行格式。
public sealed record LoggerSection : Section, ILoggerOptions
{
    // 日志配置的段名。
    public override string SectionName => LoggerFactory.ConfigName;

    /// <summary>
    ///     返回一份新的默认日志配置。
    ///     说明：省略 [logging] 段时，只向控制台输出 Info 及以上级别的日志，使用默认行格式。
    /// </summary>
    public static LoggerSection Default => new();

    /// <summary>
    ///     设置各日志类别的最低输出级别。
    ///     说明：[logging.level] 中的 default 适用于未单独指定的类别，默认为 Info，不能设为 None。
    ///     类别名通常是写日志的类型全名，见 <see cref="global::Microsoft.Extensions.Logging.ILogger" />。
    ///     匹配时忽略大小写，按点号分隔的最长前缀生效。例如 Proto 匹配 Proto.Remote.Endpoint，但不匹配 ProtoBuf。
    ///     注意：将某个类别设为 None 可关闭该类别的日志。含点号的类别名要加引号，如 "Proto.Cluster" = "info"，否则会被解析为多层表。
    /// </summary>
    [Item("""
        level table, "default" = global
        other keys are category names: dot-prefix match, longest wins, case-insensitive
        value is a level name: trace / debug / info / warn / error / fatal
        """)]
    public Dictionary<string, Level> Level { get; init; } = [];

    /// <summary>是否输出到控制台（标准输出）。默认输出。</summary>
    [Item("write to console")]
    public bool Console { get; init; } = true;

    /// <summary>
    ///     设置控制台和日志文件共用的每行日志格式。
    ///     说明：省略此项时使用 LoggerFactory.DefaultTemplate。模板中的字段用花括号标注。
    ///     {Timestamp:格式} 使用 C# 日期时间格式，MM 表示月，mm 表示分，HH 和 hh 分别使用 24 和 12 小时制，
    ///     ff 和 fff 分别保留两位和三位小数秒，zzz 表示时区偏移。
    ///     {Level:u3} 表示三个字母的级别，{SourceContext} 表示类别，{Message:l} 表示消息，
    ///     {Exception} 表示异常堆栈，{MessageTemplate} 表示原始消息模板。其他字段取同名事件属性，缺失时显示为空。
    ///     注意：模板不能为空或全为空白，且必须包含区分大小写的 {Message}，否则启动失败。
    ///     {Message:l} 和 {Message,-20} 等带格式或对齐宽度的写法也有效。需要换行时请在末尾加上 {NewLine}。
    /// </summary>
    [Item("line template, must contain {Message}")]
    public string Template { get; init; } = LoggerFactory.DefaultTemplate;

    /// <summary>文件输出设置；<see cref="FileOptions.Path" /> 为空时不写文件。</summary>
    [Item("file output")]
    public FileOptions File { get; init; } = new();
}
