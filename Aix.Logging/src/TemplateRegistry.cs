using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Aix.Logging;

/// <summary>
/// 模板登记簿：按消息模板串计数。模板串就是日志的身份（xis 那边 md5(格式串) 的等价物，
/// 这里直接用原文，还能拿它 grep 回代码），按量优化日志（删哪条、调哪个级别）时哪句模板吵一目了然。
/// GatedLogger 每放行一条日志就把它的模板带过来 +1。每条日志管道一份，随管道建（Logger.Config 切换管道后从头计数）。
/// 同时记着各模板的 {MessageTemplate} 属性值，供输出模板渲染用（桥不自带这个字段，靠推 scope 补上）。
/// </summary>
internal sealed class TemplateRegistry
{
    private readonly ConcurrentDictionary<string, StrongBox<long>> _counts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Dictionary<string, object>> _scopes = new(StringComparer.Ordinal);

    // 输出模板配了 {MessageTemplate}（带 :l 这类格式后缀也算）才给日志挂模板属性
    // （每次日志要推一个 scope，见 GatedLogger），没配不掏这份钱
    public bool WantsMessageTemplate { get; }

    public TemplateRegistry(bool wantsMessageTemplate)
    {
        WantsMessageTemplate = wantsMessageTemplate;
    }

    // 给一个模板 +1；计数加在各自的盒子上（Interlocked），不加锁，并发下也精确
    public void Count(string? template)
    {
        if (template is null) return;
        Interlocked.Increment(ref _counts.GetOrAdd(template, static _ => new StrongBox<long>()).Value);
    }

    // 这个模板的 {MessageTemplate} 属性值：同一个模板反复用同一个字典（内容不可变，跨线程共享安全）
    public Dictionary<string, object> ScopeOf(string template)
    {
        return _scopes.GetOrAdd(template, static t => new Dictionary<string, object> { ["MessageTemplate"] = t });
    }

    // 各模板从当前管道启用以来的条数，多的排前面，同数按模板串排稳定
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
