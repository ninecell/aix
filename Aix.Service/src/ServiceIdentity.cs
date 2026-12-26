using System.Collections.Concurrent;
using Aix.Core;

namespace Aix.Service;

public class ServiceIdentity : IServiceIdentity
{
    internal const string Main = "main";
    private static readonly ConcurrentDictionary<string, Counter> Counters = new();

    public ServiceIdentity(string kind, string? uid = null)
    {
        Kind = kind;
        Uid = uid ?? Main;
    }

    public ServiceIdentity(string kind, int? uid = null)
    {
        Kind = kind;
        Uid = uid != null ? $"{uid}" : Main;
    }

    public string Kind { get; }
    public string Uid { get; }

    public override string ToString()
    {
        return $"{Kind}:{Uid}";
    }

    // 自动为 service meta 生成下一个 identity
    public static ServiceIdentity Next(ServiceDescriptor meta)
    {
        if (meta.IsSingleton()) return new ServiceIdentity(meta.Kind, Main);
        var counter = Counters.GetOrAdd(meta.Kind, _ => new Counter());
        var n = Interlocked.Increment(ref counter.Value);
        return new ServiceIdentity(meta.Kind, n);
    }

    private sealed class Counter
    {
        public int Value;
    }
}
