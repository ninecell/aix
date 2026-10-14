using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 包在真正写日志的 logger 前面的级别闸门：先查级别表，不够级别的当场返回，连日志对象都不生成。
/// 级别表没变时解析结果缓存在手里，热路径就是一次版本号比对加一次枚举比较。
/// Microsoft.Extensions.Logging 的 Log 扩展方法不先查 IsEnabled，所以 Log 里也要再拦一次。
/// </summary>
internal sealed class GatedLogger : ILogger
{
    private readonly string _name;
    private readonly ILogger _inner;
    private readonly LevelTable _table;

    // 缓存的解析结果与解析它时的版本号；-1 表示还没解析过
    private int _version = -1;
    private Level _resolved;

    public GatedLogger(string name, ILogger inner, LevelTable table)
    {
        _name = name;
        _inner = inner;
        _table = table;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        // None 不是级别，是"关闭"的记号
        if (logLevel == LogLevel.None)
        {
            return false;
        }
        int version = _table.Version;
        if (_version != version)
        {
            _resolved = _table.EffectiveLevel(_name);
            _version = version;
        }
        return (Level)logLevel >= _resolved;
    }

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _inner.Log(logLevel, eventId, state, exception, formatter);
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _inner.BeginScope(state);
}
