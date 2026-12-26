namespace Aix.Logging;

/// <summary>
/// 指定日志的严重程度，也用于设置要记录的最低级别。
/// 说明：[logging.level] 中的级别名不区分大小写。Trace 和 Fatal 没有同名的日志扩展方法。
/// 注意：各项数值须与 Microsoft.Extensions.Logging.LogLevel 一致，两个枚举之间直接转换。
/// </summary>
public enum Level
{
    /// <summary>最细的跟踪信息。</summary>
    Trace = 0,

    /// <summary>调试信息。</summary>
    Debug = 1,

    /// <summary>常规运行信息（默认级别）。</summary>
    Info = 2,

    /// <summary>需要留意但不影响正常运行的情况。</summary>
    Warn = 3,

    /// <summary>导致当前操作失败的错误。</summary>
    Error = 4,

    /// <summary>可能导致进程无法继续运行的严重错误。</summary>
    Fatal = 5,

    /// <summary>关闭指定类别的日志。
    /// 注意：不能将 None 设为默认级别，配置或运行时设置都会抛出异常。</summary>
    None = 6
}
