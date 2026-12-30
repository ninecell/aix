using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Aix.Logging;

/// <summary>
/// 统计当前日志管道中各消息模板的使用次数，并提供输出模板原文所需的属性。
/// 说明：只统计通过级别检查的日志，切换管道后重新计数。
/// </summary>
internal sealed class TemplateRegistry(bool wantsMessageTemplate)
{
    // 按模板原文分别累计使用次数。
    private readonly ConcurrentDictionary<string, StrongBox<long>> _counts = new(StringComparer.Ordinal);
    // 缓存每个模板对应的作用域属性。
    private readonly ConcurrentDictionary<string, Dictionary<string, object>> _scopes = new(StringComparer.Ordinal);

    // 输出格式是否需要 {MessageTemplate} 属性。
    public bool WantsMessageTemplate { get; } = wantsMessageTemplate;

    // 将指定模板的使用次数加一，忽略没有模板的日志。
    public void Count(string? template)
    {
        if (template is null) return;
        Interlocked.Increment(ref _counts.GetOrAdd(template, static _ => new StrongBox<long>()).Value);
    }

    // 为日志作用域提供模板原文，供输出时填入 {MessageTemplate}。
    // 注意：同一模板的字典会被多个线程共用，取出后不要修改。
    public Dictionary<string, object> ScopeOf(string template)
    {
        return _scopes.GetOrAdd(template, static t => new Dictionary<string, object> { ["MessageTemplate"] = t });
    }

    // 汇总消息模板的使用次数，便于找出最常出现的日志。
    // 说明：按次数降序排列，次数相同时按模板原文升序排列。
    public IReadOnlyList<(string Template, long Count)> Snapshot()
    {
        return
        [
            .. _counts.Select(pair => (pair.Key, pair.Value.Value))
                .OrderByDescending(pair => pair.Item2)
                .ThenBy(pair => pair.Item1, StringComparer.Ordinal)
        ];
    }
}
