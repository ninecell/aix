namespace Aix.Logging.Options;

/// <summary>
/// 日志配置的形状：哪些级别的日志要写、要不要输出到控制台、写不写文件、每行日志长什么样。
/// 接口只定形状，不给默认值——本库是底层库，只消费调用方传进来的配置，不为配置默认值负责；
/// 配置默认值的唯一一份在调用方的实现（服务端是 Aix.Hosting 的 LoggerSection），配置文件里对应 [logging] 段。
/// 唯一的例外是默认行格式的原文：LoggerFactory.Config 之前的出厂默认控制台输出也要有格式，所以它放在 LoggerFactory.DefaultTemplate。
/// </summary>
public interface ILoggerOptions
{
    /// <summary>
    /// 级别表：键是类别名，值是该类别的级别；没单独指定的类别按保留键 "default" 的值过滤，一个都没写按 Info。
    /// 匹配规则与配置写法详见调用方的实现（服务端是 Aix.Hosting 的 LoggerSection.Level）。
    /// </summary>
    Dictionary<string, Level> Level { get; }

    /// <summary>是否输出到控制台（标准输出）。</summary>
    bool Console { get; }

    /// <summary>
    /// 每行日志的格式（控制台与文件共用一个）。必须包含 {Message}（区分大小写，{Message:l} 这样带格式、{Message,-20} 这样带对齐宽度的也算）；
    /// 留空或全是空白也不行——要用默认格式，调用方给的配置里就保持默认值（LoggerFactory.DefaultTemplate）。
    /// </summary>
    string Template { get; }

    /// <summary>文件输出设置；<see cref="FileOptions.Path" /> 为空时不写文件。写文件需要输出实现支持，内置控制台实现只认 Path 为空。</summary>
    FileOptions File { get; }
}
