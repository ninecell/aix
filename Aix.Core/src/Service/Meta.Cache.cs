using System.Collections.Concurrent;

namespace Aix.Core.Service;

public readonly partial struct Meta
{
    private static readonly ConcurrentDictionary<string, Meta> Cache = new();

    // 同一个服务可以重复登记，但不同的类不能共用一个 kind。
    public static void Add(Meta meta)
    {
        Register(meta);
    }

    private static Meta Register(Meta meta)
    {
        // 两个线程可能同时首次登记。校验通过才允许写入，比较时以实际登记成功的那份为准。
        var registered = Cache.GetOrAdd(meta.Kind, static (_, candidate) =>
        {
            Services.CheckShape(candidate.Class);
            return candidate;
        }, meta);
        registered.CheckConflict(meta);
        return registered;
    }

    internal void CheckConflict(Meta candidate)
    {
        if (this != candidate)
            throw new Exception($"conflict service metadata found: {candidate}, {this}");
    }

    // 热更时用新的 meta 替换旧的 meta
    // 以便能让旧的 ALC 不会因为 meta.Type 被框架层持有导致旧的 ALC 无法释放
    // 权重等声明值随新 [Service] 特性一起进来,不从旧 meta 继承
    public static void Replace(Meta meta)
    {
        // Replace = 严格换:没登记过的 kind 报错,不做静默插入
        if (!Cache.TryGetValue(meta.Kind, out _))
            throw new Exception($"cannot replace '{meta.Kind}': not registered");
        Cache[meta.Kind] = meta;
    }

    public static bool Get<T>(out Meta meta) where T : ServiceBase
    {
        var requested = Resolve<T>();
        if (Get(requested.Kind, out meta) && meta == requested) return true;
        meta = default;
        return false;
    }

    // 根据类型获取 service meta
    public static bool Get(string kind, out Meta meta)
    {
        return Cache.TryGetValue(kind, out meta);
    }

    // return a readonly map
    public static IReadOnlyDictionary<string, Meta> Metas => Cache.AsReadOnly();
}
