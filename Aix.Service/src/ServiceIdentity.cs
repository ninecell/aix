using System.Collections.Concurrent;
using System.Globalization;

namespace Aix.Service;

public class ServiceIdentity
{
    /// <summary>
    ///     单例服务的默认 identity（single 预设）。
    ///     注意：每个服务的 identity 不要求全局唯一，只有 Kind + Identity 才要求全局唯一
    /// </summary>
    private static readonly ServiceIdentity Default = new("main");

    private static readonly ConcurrentDictionary<string, Counter> Counters = new();

    private ServiceIdentity(string value)
    {
        Value = value;
    }

    /// 与 Proto.Cluster 对接的唯一形态，构造时就定死。
    private string Value { get; }

    // 从 int 类型的 id 构建 identity 实例
    public static ServiceIdentity Of(int id)
    {
        return new ServiceIdentity(id.ToString(CultureInfo.InvariantCulture));
    }

    // 从 long 类型的 id 构建 identity 实例
    public static ServiceIdentity Of(long id)
    {
        return new ServiceIdentity(id.ToString(CultureInfo.InvariantCulture));
    }

    // 从 string 类型的 id 构建 identity 实例
    public static ServiceIdentity Of(string id)
    {
        return new ServiceIdentity(id ?? throw new ArgumentNullException(nameof(id)));
    }

    public override string ToString()
    {
        return Value;
    }

    // 自动为 service meta 生成下一个 identity
    public static ServiceIdentity Next(ServiceDescriptor meta)
    {
        if (meta.IsSingleton()) return Default;
        var counter = Counters.GetOrAdd(meta.Kind, _ => new Counter());
        var n = Interlocked.Increment(ref counter.Value);
        return Of(n);
    }

    private sealed class Counter
    {
        public int Value;
    }
}
