using System.Collections.Concurrent;

namespace Aix.Alc;

internal static partial class Registry
{
    private static readonly ConcurrentDictionary<string, Metadata> MetaCache = new();

    // 整批入册: 先整批验、后整批入。撞名(与名册已入册的份、或同批里的另一份)时一条都不进,
    // 调用方拿到的名册全有或全无——扫描降级路径(Aix.Cli 两段扫描)靠这条不留半可用
    internal static void AddMeta(Metadata meta)
    {
        lock (Gate)
        {
            if (MetaCache.TryGetValue(meta.Name, out var old) && old != meta)
                throw Ambiguous(meta, old);
            MetaCache.TryAdd(meta.Name, meta);
        }
    }


    internal static Metadata? GetMeta(string name)
    {
        return MetaCache.GetValueOrDefault(name);
    }


    internal static IReadOnlyDictionary<string, Metadata> Metas()
    {
        return MetaCache.AsReadOnly();
    }

    internal static IReadOnlyList<string> Files()
    {
        return [.. MetaCache.Values.Select(m => m.File)];
    }
}
