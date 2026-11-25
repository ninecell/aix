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

    // 根据 dll 文件加载程序集
    // cache: 是否缓存加载的程序集对象
    // 常规情况下是需要缓存的，只有再试图加载不同版本的程序集(比如: 热更)时，才主动选择先不缓存
    // 否则会出现多程序集版本并存的情况
    internal static Assembly Require(string file, bool? cache = true)
    {
        lock (Gate)
        {
            // TODO: 因为加载程序集的操作也不会太频繁，这里就直接读 metadata 了
            //       如果后续需要优化性能，可以考虑建立一个 file -> name 的映射
            var meta = Metadata.Read(file);
            AssemblyCache.TryGetValue(meta.Name, out var old);
            if (old != null)
            {
                VerifyGuid(meta, old);
                return old;
            }

            // 名字归 Default 侧(Default 已装/TPA): 交给 Default 装载。
            if (Defaults.Taken(meta.Name)) return Defaults.LoadAssembly(file);

            // 业务侧的程序集，由可卸载 ALC 加载
            var asm = LoadAssemblyByCustomAlc(meta);
            if (cache != true) return asm;

            AssemblyCache.TryAdd(meta.Name, asm);
            return asm;
        }
    }


    // 撞名报错: 带两份的文件路径, 报的是"谁跟谁撞"
    private static Exception Ambiguous(Metadata meta, Metadata old)
    {
        return new Exception($"found ambiguous assembly: {meta.Name}, in files: {meta.File},{old.File}");
    }

    // 使用自定义、可卸载的 AssemblyContext 加载程序集
    // 会一并将该程序集的依赖加载进来
    private static Assembly LoadAssemblyByCustomAlc(Metadata meta)
    {
        var alc = new AssemblyContext(meta);
        Assembly assembly;
        try
        {
            // 使用 stream 的方式加载 dll 可以让进程不持有文件引用
            // 在 windows 下可以不锁文件
            // 在 linux/windows 下可以读取到最新的文件
            using var stream = File.OpenRead(meta.File);
            assembly = alc.LoadFromStream(stream);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{meta.File}'", e);
        }

        VerifyGuid(meta, assembly);
        return assembly;
    }

    // 装载后对账: 懒装下一个 dll 从扫描到第一次装载可能隔很久, 期间文件可能已被换过,
    // 装进来的字节与名册记的 MVID 对不上就报错, 不让名册的旧账与磁盘上的新版混进同一进程。
    // 只多读一个元数据字段(ModuleVersionId), 与 Meta.Read 记的是同一个 MVID。
    // 报错带 loaded from 供分辨成因: 空串=流装载的全新字节(文件真的换过),
    // 有路径=名字被 TPA/已装份顶掉(文件没变, 见 Defaults.LoadAssembly 的三条规矩)
    private static void VerifyGuid(Metadata meta, Assembly assembly)
    {
        var loaded = assembly.ManifestModule.ModuleVersionId;
        if (loaded != meta.Guid)
            throw new Exception(
                $"assembly file changed since scan (or shadowed by a TPA/already-loaded copy): {meta.Name}, " +
                $"registry {meta.Guid}, loaded {loaded}, file: '{meta.File}', loaded from: '{assembly.Location}'");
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
            // MetaCache.Clear();
        }
    }
}
