using System.Collections.Concurrent;

namespace Aix.Alc;

internal static partial class Registry
{
    // 按程序集名查, 不区分大小写: 与 AssemblyCache、运行时按名解析同一个口径。
    // 比较器直接写, 不借 Registry.cs 的 NoCase: 分部类跨文件的静态字段谁先初始化没有保证,
    // 这里先跑的话 NoCase 还是 null, 字典会悄悄退回区分大小写
    private static readonly ConcurrentDictionary<string, Metadata> MetaCache = new(StringComparer.OrdinalIgnoreCase);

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
