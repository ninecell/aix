using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 包在真正写日志的 logger 前面的级别闸门：先查级别表，不够级别的当场返回，连日志对象都不生成。
/// 级别表没变时解析结果缓存在手里，每条日志判断级别时就是一次版本号比对加一次枚举比较。
/// Microsoft.Extensions.Logging 的 Log 扩展方法不先查 IsEnabled，所以 Log 里也要再拦一次。
/// 顺带在这里记各模板的账：模板串就是日志的身份，藏在 state 的 {OriginalFormat} 里
/// （短名、直写 Log 的模板重载都带），过得了级别闸门的才计数；
/// 输出模板配了 {MessageTemplate} 再把模板串挂成日志属性（要推一个 scope，没配就不掏这份钱）。
/// </summary>
internal sealed class GatedLogger(string name, ILogger inner, LevelTable table, TemplateRegistry templates) : ILogger
{
    // 缓存的解析结果；null 表示还没解析过
    private Resolved? _resolved;

    public bool IsEnabled(LogLevel logLevel)
    {
        // None 不是级别，是"关闭"的记号
        if (logLevel == LogLevel.None) return false;
        var version = table.Version;
        var resolved = Volatile.Read(ref _resolved);
        if (resolved is not null && resolved.Version == version) return (Level)logLevel >= resolved.Level;
        resolved = new Resolved(version, table.EffectiveLevel(name));
        Volatile.Write(ref _resolved, resolved);

        return (Level)logLevel >= resolved.Level;
    }

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var template = TemplateOf(state);
        templates.Count(template);
        using var scope = template is not null && templates.WantsMessageTemplate
            ? inner.BeginScope(templates.ScopeOf(template))
            : null;
        inner.Log(logLevel, eventId, state, exception, formatter);
    }

    // 消息模板在 state 里以 "{OriginalFormat}" 键出现（Microsoft.Extensions.Logging 的规矩），通常排在值后面——
    // 从尾巴往前找往往一步就中；用下标循环不走枚举器，热的路径不分配
    private static string? TemplateOf<TState>(TState state)
    {
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> pairs) return null;
        for (var i = pairs.Count - 1; i >= 0; i--)
            if (pairs[i].Key == "{OriginalFormat}")
                return pairs[i].Value as string;
        return null;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return inner.BeginScope(state);
    }

    // 版本号和级别并成一个对象，引用赋值是原子的，读到的永远是完整的一对。分成两个字段的话，
    // 两个线程同时重新解析可能把新版本号和旧级别拼在一起缓存，错的配对会一直用到下一次改级别
    private sealed record Resolved(int Version, Level Level);
}
