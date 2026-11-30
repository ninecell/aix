using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Aix.Utils;

namespace Aix.Alc;

public static partial class Assemblies
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // Require 装载段的锁: 名册是进程级, 并发调用在这里排成一路
    private static readonly Lock Gate = new();

    // 正在运行中的程序集
    private static readonly ConcurrentDictionary<string, Assembly> AssemblyCache = new(NoCase);


    // 加载程序集并保存到缓存中
    // 加载期间会进行新旧版本检查，也会检查缓存中是否存在
    // 如果存在且不冲突，则返回已有版本
    private static Assembly RequireAndCache(string file)
    {
        file = Paths.Absolute(file);
        lock (Gate)
        {
            if (Defaults.Taken(file)) return Defaults.LoadAssembly(file);

            var meta = Metadata.GetByFile(file)
                       ?? throw new Exception($"assembly metadata not loaded: '{file}'");

            // 真正装载过的，直接返回
            var cached = GetAssembly(meta.Name);
            if (cached != null) return cached;

            // 有元数据，但还没真正装载：
            // 读取这次要执行的字节，不再进入 MLC
            var bytes = File.ReadAllBytes(file);

            // 防止 Scan 之后文件被换掉，旧元数据配上了新代码
            VerifyMvid(meta, bytes);

            // 复用已有 meta，只做真正装载
            var assembly = LoadFromStream(meta, bytes);
            AssemblyCache.TryAdd(meta.Name, assembly);
            return assembly;
        }
    }

    private static void VerifyMvid(Metadata meta, byte[] bytes)
    {
        using var pe = new PEReader(
            ImmutableCollectionsMarshal.AsImmutableArray(bytes));

        if (!pe.HasMetadata)
            throw new BadImageFormatException(
                $"no assembly metadata found: '{meta.Dll}'");

        var reader = pe.GetMetadataReader();
        var actual = reader.GetGuid(reader.GetModuleDefinition().Mvid);

        if (actual != meta.Guid)
            throw new Exception(
                $"assembly file changed since scan: '{meta.Dll}', " +
                $"scanned:{meta.Guid}, current:{actual}");
    }

    // 临时加载一个程序集，不保存到缓存，也不做冲突检查
    // 适用于 热更第一步: 加载新程序集等场景
    private static (Metadata, Assembly) LoadFromFile(string file)
    {
        file = Paths.Absolute(file);
        var bytes = File.ReadAllBytes(file);
        var meta = Metadata.ReadFromStream(file, bytes, true, false);
        if (meta == null) throw new Exception($"failed to load assembly '{file}'");

        var asm = Defaults.Taken(file) ? Defaults.LoadAssembly(file) : LoadFromStream(meta, bytes);
        return (meta, asm);
    }

    private static Assembly LoadFromStream(Metadata meta, byte[] bytes)
    {
        var alc = new AssemblyContext(meta);
        Assembly assembly;
        try
        {
            // 运行时加载器使用另一条流，但底下仍是同一个 byte[]，没有复制整个数组
            using var stream = new MemoryStream(bytes, 0, bytes.Length, false, true);
            assembly = alc.LoadFromStream(stream);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{meta.Dll}'", e);
        }

        return assembly;
    }

    // 根据程序集名称(非文件名) 获取 AssemblyInfo 实例
    private static Assembly? GetAssembly(string name)
    {
        lock (Gate)
        {
            return AssemblyCache.GetValueOrDefault(name);
        }
    }

    // 清空名册与现役表, 测试隔离用(清完可重新 Scan/Require; 已建 ALC 不主动卸, 丢给 GC 收)
    // 进 Gate 清: Require 装载段持有同一把锁, 不然它会把刚装好的条目 TryAdd 回已清空的表里
    internal static void Clear()
    {
        throw new NotImplementedException();
    }
}
