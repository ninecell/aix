using System.Collections.Concurrent;
using Aix.Core;

namespace Aix.Service;

// 用服务种类和实例标识表示一个服务实例的身份。
public class ServiceIdentity : IServiceIdentity
{
    // 未指定实例标识时使用的名称，也是单例唯一允许的标识。
    internal const string Main = "main";
    // 按服务种类分别记录自动分配的实例编号。
    private static readonly ConcurrentDictionary<string, Counter> Counters = new();

    // 使用服务种类和字符串标识创建身份，标识为 null 时使用 main。
    public ServiceIdentity(string kind, string? uid = null)
    {
        Kind = kind;
        Uid = uid ?? Main;
    }

    // 使用服务种类和数字编号创建身份，编号为 null 时使用 main。
    public ServiceIdentity(string kind, int? uid = null)
    {
        Kind = kind;
        Uid = uid != null ? $"{uid}" : Main;
    }

    // 服务声明中的种类名称。
    public string Kind { get; }
    // 同一种服务中用于区分实例的标识。
    public string Uid { get; }

    // 按 Kind:Uid 格式返回服务身份。
    public override string ToString()
    {
        return $"{Kind}:{Uid}";
    }

    // 为指定服务生成下一个实例身份。
    // 说明：单例始终使用 main，其他服务按种类从 1 递增编号。此方法不检查手动分配的标识。
    public static ServiceIdentity Next(ServiceDescriptor meta)
    {
        if (meta.IsSingleton()) return new ServiceIdentity(meta.Kind, Main);
        var counter = Counters.GetOrAdd(meta.Kind, _ => new Counter());
        var n = Interlocked.Increment(ref counter.Value);
        return new ServiceIdentity(meta.Kind, n);
    }

    // 保存同一种服务的自动编号，供多个线程共同更新。
    private sealed class Counter
    {
        // 最近一次自动分配的编号。
        public int Value;
    }
}
