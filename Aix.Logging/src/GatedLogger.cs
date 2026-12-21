using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 包在真正写日志的 logger 前面的级别闸门：先查级别表，不够级别的当场返回，连日志对象都不生成。
/// 管道和级别表都没变时，解析结果缓存在手里，每条日志判断级别就是一次管道引用比对、一次版本号比对和一次枚举比较。
/// 当 <see cref="LoggerFactory.Config"/> 或 <see cref="LoggerFactory.Dispose"/> 切换输出管道时，已有实例会自动切到新管道的
/// 底层 logger 和级别表，调用方缓存的 <see cref="ILogger"/> 字段无需重新获取。
/// 顺带在这里记各模板的账：模板串藏在 state 的 {OriginalFormat} 里，过得了级别闸门的才计数；
/// 输出模板配了 {MessageTemplate} 再把模板串挂成日志属性（要推一个 scope，没配就不掏这份钱）。
/// </summary>
internal sealed class GatedLogger(string name) : ILogger
{
    private State? _state;

    public bool IsEnabled(LogLevel logLevel)
    {
        // None 不是级别，是"关闭"的记号
        if (logLevel == LogLevel.None) return false;
        return (Level)logLevel >= Resolve().Level;
    }

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.None) return;
        var current = Resolve();
        if ((Level)logLevel < current.Level) return;

        var templates = current.Pipeline.Templates;
        var template = TemplateOf(state);
        templates.Count(template);
        using var scope = template is not null && templates.WantsMessageTemplate
            ? current.Inner.BeginScope(templates.ScopeOf(template))
            : null;
        current.Inner.Log(logLevel, eventId, state, exception, formatter);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return Resolve().Inner.BeginScope(state);
    }

    private State Resolve()
    {
        var pipeline = LoggerFactory.Pipeline;
        var current = Volatile.Read(ref _state);
        if (current is not null
            && ReferenceEquals(current.Pipeline, pipeline)
            && current.LevelVersion == pipeline.Levels.Version)
            return current;

        // 仅级别表变化时复用同一条管道的 inner，管道切换时才向新管道拿新 inner。
        // 必须先读 Version 再算 EffectiveLevel，避免把旧级别配新版本号缓存下来
        var inner = current is not null && ReferenceEquals(current.Pipeline, pipeline)
            ? current.Inner
            : pipeline.CreateInner(name);
        var version = pipeline.Levels.Version;
        var level = pipeline.Levels.EffectiveLevel(name);
        current = new State(pipeline, inner, version, level);
        Volatile.Write(ref _state, current);
        return current;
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

    // 管道、底层 logger、级别版本号与解析后的级别并成一个不可变对象，引用赋值是原子的，读到的永远是一致的一套
    private sealed record State(LogPipeline Pipeline, ILogger Inner, int LevelVersion, Level Level);
}
