using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 按类别过滤日志，只统计并转发达到最低级别的日志。
/// 说明：<see cref="LoggerFactory.Config"/> 或 <see cref="LoggerFactory.Dispose"/> 切换输出后，
/// 已有的 <see cref="ILogger"/> 会自动使用新的输出和级别设置。
/// </summary>
internal sealed class GatedLogger(string name) : ILogger
{
    // 缓存当前类别的输出和最低级别。
    private State? _state;

    // 在构造日志消息前判断该级别能否通过当前类别的过滤规则。
    // 注意：此检查不判断控制台或文件输出是否开启。
    public bool IsEnabled(LogLevel logLevel)
    {
        // None 表示关闭日志，不能按枚举值大小判断。
        if (logLevel == LogLevel.None) return false;
        return (Level)logLevel >= Resolve().Level;
    }

    // 统计通过级别检查的消息模板，并把日志交给当前输出。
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
        // 只有输出格式需要模板原文时，才创建作用域传递这个属性。
        using var scope = template is not null && templates.WantsMessageTemplate
            ? current.Inner.BeginScope(templates.ScopeOf(template))
            : null;
        current.Inner.Log(logLevel, eventId, state, exception, formatter);
    }

    // 为当前日志输出创建作用域，供后续日志附带上下文。
    // 注意：输出实现不支持作用域时可能返回 null，切换输出时不会迁移已有作用域。
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return Resolve().Inner.BeginScope(state);
    }

    // 获取当前类别的日志记录器和最低级别，配置变更后不再沿用旧的输出或级别。
    private State Resolve()
    {
        var pipeline = LoggerFactory.Pipeline;
        var current = Volatile.Read(ref _state);
        if (current is not null
            && ReferenceEquals(current.Pipeline, pipeline)
            && current.LevelVersion == pipeline.Levels.Version)
            return current;

        // 只改级别不影响输出，无需重新创建日志记录器。
        // 必须先读版本号再查级别，避免把旧级别和新版本号一起缓存。
        var inner = current is not null && ReferenceEquals(current.Pipeline, pipeline)
            ? current.Inner
            : pipeline.CreateInner(name);
        var version = pipeline.Levels.Version;
        var level = pipeline.Levels.EffectiveLevel(name);
        current = new State(pipeline, inner, version, level);
        Volatile.Write(ref _state, current);
        return current;
    }

    // 从日志属性中提取消息模板原文，用于统计和输出；找不到时返回 null。
    private static string? TemplateOf<TState>(TState state)
    {
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> pairs) return null;
        // Microsoft.Extensions.Logging 通常把 {OriginalFormat} 放在末尾，从后往前查更快。
        for (var i = pairs.Count - 1; i >= 0; i--)
            if (pairs[i].Key == "{OriginalFormat}")
                return pairs[i].Value as string;
        return null;
    }

    // 保存同一份输出配置及其对应的级别和版本号，避免并发读取时混用不同版本。
    private sealed record State(LogPipeline Pipeline, ILogger Inner, int LevelVersion, Level Level);
}
