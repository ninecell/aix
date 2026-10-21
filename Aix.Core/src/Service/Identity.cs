using System.Collections.Concurrent;
using System.Globalization;

namespace Aix.Core.Service;

public readonly record struct Identity
{
    private sealed class Counter
    {
        public int Value;
    }

    /// <summary>
    /// 单例服务的默认 identity（single 预设）。
    /// 注意：每个服务的 identity 不要求全局唯一，只有 Kind + Identity 才要求全局唯一
    /// </summary>
    public static readonly Identity Default = new("main");

    private static readonly ConcurrentDictionary<string, Counter> Counters = new();

    /// 与 Proto.Cluster 对接的唯一形态，构造时就定死。
    private string Value { get; }

    private Identity(string value)
    {
        Value = value;
    }

    // 从 int 类型的 id 构建 identity 实例
    public static Identity Of(int id)
    {
        return new Identity(id.ToString(CultureInfo.InvariantCulture));
    }

    // 从 long 类型的 id 构建 identity 实例
    public static Identity Of(long id)
    {
        return new Identity(id.ToString(CultureInfo.InvariantCulture));
    }

    // 从 string 类型的 id 构建 identity 实例
    public static Identity Of(string id)
    {
        return new Identity(id ?? throw new ArgumentNullException(nameof(id)));
    }

    public override string ToString()
    {
        return Value;
    }

    // 自动为 service meta 生成下一个 identity
    public static Identity Next(Meta meta)
    {
        if (meta.IsSingleton()) return Default;
        var counter = Counters.GetOrAdd(meta.Kind, _ => new Counter());
        var n = Interlocked.Increment(ref counter.Value);
        return Of(n);
    }
}
