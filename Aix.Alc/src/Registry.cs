using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Alc;

// 程序集注册表
internal static class Registry
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    private static readonly ConcurrentDictionary<string, Meta> MetaCache = new(NoCase);

    // Require 装载段的锁: 名册是进程级, 并发调用在这里排成一路
    private static readonly Lock Gate = new();

    // 正在运行中的程序集
    private static readonly ConcurrentDictionary<string, Assembly> AssemblyCache = new(NoCase);

    // 根据 dll 文件加载程序集
    // cache: 是否缓存加载的程序集对象
    // 常规情况下是需要缓存的，只有再试图加载不同版本的程序集(比如: 热更)时，才主动选择先不缓存
    // 否则会出现多程序集版本并存的情况
    internal static Assembly Require(string file, bool? cache = true)
    {
        var meta = GetMetaByFile(file);
        return Require(meta, cache);
    }

    internal static Assembly Require(Meta meta, bool? cache = true)
    {
        var assembly = GetAssembly(meta.Name);
        if (assembly != null) return assembly;

        lock (Gate)
        {
            // 名字归 Default 侧(Default 已装/TPA/aix 同目录): 交给 Default 装载。
            if (Defaults.Taken(meta.Name)) return LoadAssemblyByDefaultAlc(meta);

            // 锁里再查一遍: 排队期间别的调用可能已经把这根装进来了
            assembly = GetAssembly(meta.Name) ?? LoadAssemblyByCustomAlc(meta);
            if (cache == true) AssemblyCache.TryAdd(meta.Name, assembly);
            return assembly;
        }
    }

    internal static void AddMeta(params Meta[] metas)
    {
        foreach (var meta in metas)
        {
            MetaCache.TryGetValue(meta.Name, out var old);
            if (old == null)
            {
                MetaCache.TryAdd(meta.Name, meta);
                continue;
            }

            if (old != meta)
                throw new Exception($"found ambiguous assembly: {meta.Name}, in files: {meta.File},{old.File}");
        }
    }

    private static Assembly LoadAssemblyByDefaultAlc(Meta meta)
    {
        return Defaults.LoadAssembly(meta.File);
    }


    // 使用自定义、可卸载的 AssemblyContext 加载程序集
    // 会一并将该程序集的依赖加载进来
    private static Assembly LoadAssemblyByCustomAlc(Meta meta)
    {
        var alc = new AssemblyContext(meta);
        try
        {
            return alc.LoadFromAssemblyPath(meta.File);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{meta.File}'", e);
        }
    }

    private static Meta GetMetaByFile(string file)
    {
        file = Path.GetFullPath(file);

        var cached = MetaCache.Values.FirstOrDefault(m => m.File == file);
        if (cached is not null) return cached;

        var meta = Meta.Read(file);
        AddMeta(meta);
        return meta;
    }

    // 根据程序集名称(非文件名) 获取 AssemblyInfo 实例
    internal static Assembly? GetAssembly(string name)
    {
        return AssemblyCache.GetValueOrDefault(name);
    }

    internal static Meta? GetMeta(string name)
    {
        return MetaCache.GetValueOrDefault(name);
    }

    // 名册上全部现役程序集, 发现 [Service] 扫全量用
    internal static IReadOnlyList<Assembly> Assemblies()
    {
        return [.. AssemblyCache.Values];
    }

    internal static IReadOnlyDictionary<string, Meta> Metas()
    {
        return MetaCache.AsReadOnly();
    }

    internal static IReadOnlyList<string> Files()
    {
        return [.. MetaCache.Values.Select(m => m.File)];
    }

    // 清空名册与现役表, 测试隔离用(清完可重新 Scan/Require; 已建 ALC 不主动卸, 丢给 GC 收)
    // 进 Gate 清: Require 装载段持有同一把锁, 不然它会把刚装好的条目 TryAdd 回已清空的表里
    internal static void Clear()
    {
        lock (Gate)
        {
            AssemblyCache.Clear();
            MetaCache.Clear();
        }
    }
}
