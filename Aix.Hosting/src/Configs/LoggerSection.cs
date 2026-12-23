using Aix.Conf;
using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;

namespace Aix.Hosting.Configs;

// [logging] 段。ILoggerOptions 的生产实现：日志配置的默认值只有这一份——
// Aix.Logging 是底层库，只消费传进来的配置，不为默认值负责（形状见 ILoggerOptions）。
// 唯一的例外是默认行格式的原文：取 LoggerFactory.DefaultTemplate，LoggerFactory.Config 之前的出厂默认控制台输出用的是同一份
public sealed record LoggerSection : Section, ILoggerOptions
{
    // 段名与 LoggerFactory.ConfigName 同源：静态调用点用常量，经实例读用这个
    public override string SectionName => LoggerFactory.ConfigName;

    /// <summary>
    ///     全默认配置：只输出到控制台、Info 及以上、不写文件、默认行格式。[logging] 段没写时拿它兜底。
    ///     每次取都是新的一份，改它不影响别处；要定制就用 with 复制一份再改。
    /// </summary>
    public static LoggerSection Default => new();

    /// <summary>
    ///     级别表：键是类别名，值是该类别的级别；配置写在 [logging.level] 段，一个键一行。
    ///     "default" 是保留键 = 没单独指定的类别都按它过滤（没写按 Info；不能写 None，那等于全关，启动直接报错）。
    ///     类别名就是 <see cref="global::Microsoft.Extensions.Logging.ILogger" /> 的类别，通常是写日志那个类型的全名；
    ///     单独指定的级别按点号前缀匹配，而且只在 "." 分隔处匹配：写 Proto 管得到 Proto 和 Proto.Remote.Endpoint，
    ///     管不到 ProtoBuf；同时命中好几条时，写得最长的那条生效；类别名不分大小写。设为 None 表示该类别一条都不写。
    ///     类别名里带 "." 时要加引号，如 "Proto.Cluster" = "info"，不加引号 TOML 会把它拆成多层表。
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
    ///     每行日志的格式（控制台与文件共用一个）；不配 = 默认格式（原文见 LoggerFactory.DefaultTemplate）。
    ///     模板是带 {字段名} 占位符的文本，可用字段：{Timestamp:格式}（C# 日期格式串，大小写有别：MM 月、mm 分，
    ///     HH 24 小时制、hh 12 小时制，ff/fff 两位/三位小数秒，加 zzz 带时区）、
    ///     {Level:u3}（三个字母的级别）、{SourceContext}（类别名）、
    ///     {Message:l}（消息）、{Exception}（异常堆栈）、{NewLine}（换行）、{MessageTemplate}（消息模板原文）；
    ///     其他名字引用的是这条日志自带的事件属性（来自消息模板里的参数名），没有就渲染成空。
    ///     模板里必须包含 {Message}（区分大小写，{Message:l}、{Message,-20} 这样带格式或对齐宽度的也算），否则启动时直接报错；
    ///     配了但留空或全是空白也一样报错——要默认格式就把 template 这行从配置里删掉。
    ///     结尾要自己带 {NewLine}，控制台和文件都不会自动换行。
    /// </summary>
    [Item("line template, must contain {Message}")]
    public string Template { get; init; } = LoggerFactory.DefaultTemplate;

    /// <summary>文件输出设置；<see cref="FileOptions.Path" /> 为空时不写文件。</summary>
    [Item("file output")]
    public FileOptions File { get; init; } = new();
}
