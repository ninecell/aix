using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 包在真正写日志的 logger 前面的级别闸门：先查级别表，不够级别的当场返回，连日志对象都不生成。
/// 级别表没变时解析结果缓存在手里，每条日志判断级别时就是一次版本号比对加一次枚举比较。
/// Microsoft.Extensions.Logging 的 Log 扩展方法不先查 IsEnabled，所以 Log 里也要再拦一次。
/// </summary>
internal sealed class GatedLogger : ILogger
{
    private readonly string _name;
    private readonly ILogger _inner;
    private readonly LevelTable _table;

    // 缓存的解析结果；null 表示还没解析过
    private Resolved? _resolved;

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
        Resolved? resolved = Volatile.Read(ref _resolved);
        if (resolved is null || resolved.Version != version)
        {
            resolved = new Resolved(version, _table.EffectiveLevel(_name));
            Volatile.Write(ref _resolved, resolved);
        }
        return (Level)logLevel >= resolved.Level;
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

    // 版本号和级别并成一个对象，引用赋值是原子的，读到的永远是完整的一对。分成两个字段的话，
    // 两个线程同时重新解析可能把新版本号和旧级别拼在一起缓存，错的配对会一直用到下一次改级别
    private sealed record Resolved(int Version, Level Level);
}
