namespace Aix.Logging;

/// <summary>
/// 日志级别，也是 [logging.level] 配置段的取值（写名字，不分大小写：trace/debug/info/warn/error/fatal/none）。
/// 名字与 <see cref="ILogger"/> 的短名方法一一对应（Info/Warn/Fatal…），配置里写什么、代码里就叫什么。
/// 数字顺序与 Microsoft.Extensions.Logging.LogLevel 逐个对齐（Info=Information=2、Fatal=Critical=5、None=6），
/// 两个枚举之间直接强转互译，不查表。
/// </summary>
public enum Level
{
    /// <summary>最细的跟踪信息。</summary>
    Trace = 0,

    /// <summary>调试信息。</summary>
    Debug = 1,

    /// <summary>常规运行信息（默认级别）。</summary>
    Info = 2,

    /// <summary>可疑但不影响运行。</summary>
    Warn = 3,

    /// <summary>出错，当前操作失败。</summary>
    Error = 4,

    /// <summary>致命，整个进程/节点要完。</summary>
    Fatal = 5,

    /// <summary>关闭。不能用作默认级别（等于全关，配置里写或运行时设都会直接报错）；用于单个类别 = 整类静音。</summary>
    None = 6
}
