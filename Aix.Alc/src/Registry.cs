using System.Collections.Concurrent;
using System.Reflection;

namespace Aix.Alc;

// 程序集注册表
internal static partial class Registry
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // Require 装载段的锁: 名册是进程级, 并发调用在这里排成一路
    private static readonly Lock Gate = new();

    // 正在运行中的程序集
    private static readonly ConcurrentDictionary<string, Assembly> AssemblyCache = new(NoCase);

    // 加载程序集并保存到缓存中
    // 加载期间会进行新旧版本检查，也会检查缓存中是否存在
    // 如果存在且不冲突，则返回已有版本
    internal static Assembly Require(string file)
    {
        var path = GetAbsolutePath(file);
        lock (Gate)
        {
            using var fs = File.OpenRead(path);
            // TODO: 因为加载程序集的操作也不会太频繁，这里就直接读 metadata 了
            //       如果后续需要优化性能，可以考虑建立一个 file -> name 的映射
            var meta = Metadata.Read(path, fs);
            if (meta == null) throw new Exception($"failed to load assembly '{path}'");
            RejectSatellite(meta);

            AssemblyCache.TryGetValue(meta.Name, out var old);
            if (old != null)
            {
                var oldGuid = old.ManifestModule.ModuleVersionId;
                var newGuid = meta.Guid;
                return oldGuid != newGuid
                    ? throw new Exception($"ambiguous assembly: {path}, new:{newGuid}, old:{oldGuid}")
                    : old;
            }

            AddMeta(meta);
            if (Defaults.Taken(meta.Name)) return Defaults.LoadAssembly(path);

            var asm = Load(meta, fs);
            AssemblyCache.TryAdd(meta.Name, asm);
            return asm;
        }
    }

    // 临时加载一个程序集，不保存到缓存，也不做冲突检查
    // 适用于 热更第一步: 加载新程序集等场景
    internal static Assembly Load(string file)
    {
        var path = GetAbsolutePath(file);
        using var stream = File.OpenRead(path);
        var meta = Metadata.Read(path, stream);
        if (meta == null) throw new Exception($"failed to load assembly '{path}'");
        RejectSatellite(meta);
        return Defaults.Taken(meta.Name) ? Defaults.LoadAssembly(meta.Dll) : Load(meta, stream);
    }

    private static void RejectSatellite(Metadata meta)
    {
        if (meta.Culture.Length != 0)
            throw new Exception(
                $"satellite assembly must be loaded through its owner: '{meta.Dll}', culture '{meta.Culture}'");
    }

    private static Assembly Load(Metadata meta, FileStream stream)
    {
        var alc = new AssemblyContext(meta);
        Assembly assembly;
        try
        {
            // 使用 stream 的方式加载 dll 可以让进程不持有文件引用
            // 在 windows 下可以不锁文件
            // 在 linux/windows 下可以读取到最新的文件
            assembly = alc.LoadFromStream(stream);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{meta.Dll}'", e);
        }

        return assembly;
    }

    private static string GetAbsolutePath(string file)
    {
        return !Path.IsPathFullyQualified(file)
            ? throw new Exception($"assembly path is not absolute: '{file}'")
            : Path.GetFullPath(file);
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

    // 根据程序集名称(非文件名) 获取 AssemblyInfo 实例
    internal static Assembly? GetAssembly(string name)
    {
        lock (Gate)
        {
            return AssemblyCache.GetValueOrDefault(name);
        }
    }


    // 名册上全部现役程序集, 发现 [Service] 扫全量用
    internal static IReadOnlyList<Assembly> Assemblies()
    {
        lock (Gate)
        {
            return [.. AssemblyCache.Values];
        }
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
