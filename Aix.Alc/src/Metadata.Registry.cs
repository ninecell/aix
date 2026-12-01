using System.Collections.Concurrent;

namespace Aix.Alc;

public sealed partial record Metadata
{
    private static readonly Lock Gate = new();

    // 按程序集名查, 不区分大小写: 与 AssemblyCache、运行时按名解析同一个口径。
    // 比较器直接写, 不借 Registry.cs 的 NoCase: 分部类跨文件的静态字段谁先初始化没有保证,
    // 这里先跑的话 NoCase 还是 null, 字典会悄悄退回区分大小写
    private static readonly ConcurrentDictionary<string, Metadata> MetaCache = new(StringComparer.OrdinalIgnoreCase);

    // meta.Dll -> meta.Name 缓存
    private static readonly ConcurrentDictionary<string, string> File2NameCache = new(StringComparer.OrdinalIgnoreCase);

    // 扫描时被压住的副本: 名字在 TPA 清单里(归 Default), 不进名册; 路径 -> 副本自己的 meta。
    // 显式装载这个路径时照样交给 Default(见 Assemblies.RequireAndCache)
    private static readonly ConcurrentDictionary<string, Metadata> ShadowCache = new(StringComparer.OrdinalIgnoreCase);

    // 登记一份, 返回名册里实际登记的那份: 同名同内容的已经在册时是在册那份(这份的路径照样记下)
    private static Metadata AddMeta(Metadata meta)
    {
        lock (Gate)
        {
            if (MetaCache.TryGetValue(meta.Name.Name!, out var old) && old != meta)
                throw Ambiguous(meta, old);
            MetaCache.TryAdd(meta.Name.Name!, meta);
            File2NameCache.TryAdd(meta.Dll, meta.Name.Name!);
            return old ?? meta;
        }
    }

    private static void AddShadow(Metadata copy)
    {
        lock (Gate)
        {
            ShadowCache.TryAdd(copy.Dll, copy);
        }
    }

    internal static Metadata? GetMeta(string name)
    {
        return MetaCache.GetValueOrDefault(name);
    }

    // 按文件查名册: 只认进了名册的那个文件
    internal static Metadata? GetByFile(string file)
    {
        var name = File2NameCache.GetValueOrDefault(file);
        return name == null ? null : GetMeta(name);
    }

    // 扫描时被压住的那份副本(见 ShadowCache); 不是被压住的给 null
    internal static Metadata? GetShadow(string file)
    {
        return ShadowCache.GetValueOrDefault(file);
    }

    public static IReadOnlyDictionary<string, Metadata> Metas()
    {
        return MetaCache.AsReadOnly();
    }

    internal static IReadOnlyList<string> Files()
    {
        return [.. MetaCache.Values.Select(m => m.Dll)];
    }

    // 清空名册: 只给 Assemblies.Clear 用(测试隔离), 现役表由它一起清; 清完可以重新扫描
    internal static void Clear()
    {
        lock (Gate)
        {
            MetaCache.Clear();
            File2NameCache.Clear();
            ShadowCache.Clear();
            _scanned = false;
        }
    }

    // 撞名报错: 带两份的文件路径, 报的是"谁跟谁撞"
    private static Exception Ambiguous(Metadata meta, Metadata old)
    {
        // 路径比较口径跟文件系统走: Windows 不分大小写, 其余平台区分
        var samePath = string.Equals(meta.Dll, old.Dll,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        return samePath
            ? new Exception($"assembly file changed since scan: '{meta.Dll}', registered {old.Guid}, now {meta.Guid}")
            : new Exception($"found ambiguous assembly: {meta.Name}, in files: {meta.Dll},{old.Dll}");
    }
}
