using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 日志级别设置：一个默认级别，加上按类别名单独指定的级别。低于级别的日志不写。
/// 类别名就是 <see cref="ILogger"/> 的类别，通常是写日志那个类型的全名，如 Aix.Core.ServiceHost。
/// 单独指定的级别按前缀匹配，而且只在 "." 分隔处匹配：写 Proto 管得到 Proto 和 Proto.Remote.Endpoint，
/// 管不到 ProtoBuf；同时命中好几条时，写得最长的那条生效。
/// 配置文件里写在 [logging.level] 段：default 是默认级别，其余每个键都是一个类别名；
/// 类别名里带 "." 时要加引号，如 "Proto.Cluster" = "information"，不加引号 TOML 会把它拆成多层表。
/// </summary>
public sealed record LogLevelOptions
{
    /// <summary>默认级别：没有单独指定级别的类别都按它过滤。默认 Information。</summary>
    public LogLevel Default { get; init; } = LogLevel.Information;

    /// <summary>按类别名单独指定的级别；配置段里除 default 以外的键都收进这里。设为 None 表示该类别一条都不写。</summary>
    public Dictionary<string, LogLevel> Categories { get; init; } = [];
}
