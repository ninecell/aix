using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Utils;

namespace Aix.Alc;

public static partial class Assemblies
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 现役表的锁: 现役表是普通字典, 读写一律在这把锁里; 装载段(RequireAndCache)整段持有它,
    // 并发 Require 在这里排成一路, 同一个程序集不会装出两份
    private static readonly Lock Gate = new();

    // 现役表: 经 Require 装进自己 ALC（AssemblyLoadContext）的程序集(按程序集名); 交给 Default 的、Load 临时装的都不进表
    private static readonly Dictionary<string, Assembly> AssemblyCache = new(NoCase);


    // 按文件装载: 文件归 Default 的、扫描时被压住的副本都交给 Default, 不进现役表;
    // 其余必须已在名册里(没有就报错): 现役表里已有就直接返回; 没有就先核对 MVID（Module Version ID）,
    // 确认扫描之后文件没被换过, 再装进它自己的 ALC、记进现役表
    private static Assembly RequireAndCache(string file)
    {
        file = Paths.Absolute(file);
        lock (Gate)
        {
            if (Defaults.Taken(file)) return Defaults.LoadAssembly(file);

            // 扫描时被压住的副本(名字在 TPA 清单里, 没进名册): 照样交给 Default, 见 LoadShadowed
            if (Metadata.GetShadow(file) is { } copy) return LoadShadowed(copy);

            var meta = Metadata.GetByFile(file)
                       ?? throw new Exception($"assembly metadata not loaded: '{file}'");

            // 真正装载过的，直接返回
            var cached = GetAssembly(meta.Name.Name!);
            if (cached != null) return cached;

            // 有元数据，但还没真正装载：
            // 读取这次要执行的字节；核对 MVID 和装载共用这一个流，免得两次打开之间文件被换掉
            using var stream = File.OpenRead(file);

            // 防止 Scan 之后文件被换掉，旧元数据配上了新代码
            VerifyMvid(meta, stream);

            // 复用已有 meta，只做真正装载
            var assembly = LoadFromStream(meta, stream);
            AssemblyCache.TryAdd(meta.Name.Name!, assembly);
            return assembly;
        }
    }

    private static void VerifyMvid(Metadata meta, FileStream stream)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);

        if (!pe.HasMetadata) throw new NoMetadataException(meta.Dll);

        var reader = pe.GetMetadataReader();
        var actual = reader.GetGuid(reader.GetModuleDefinition().Mvid);

        if (actual != meta.Guid)
            throw new Exception($"assembly file changed: '{meta.Dll}'");
    }

    // 被压住的副本交给 Default, 拿到的是 Default 那份(版本不高于它的副本都兼容)
    private static Assembly LoadShadowed(Metadata copy)
    {
        NotNewerThanDefault(copy);
        return Defaults.LoadAssembly(copy.Dll);
    }

    // 名字在 TPA 清单里的文件比 TPA 那份新: Default 装不了它, 先报清楚原因, 不让运行时报"清单定义不匹配"
    private static void NotNewerThanDefault(Metadata meta)
    {
        // 名字在 TPA 清单里(调用方已判过), TPA 文件一定在
        var runtime = AssemblyName.GetAssemblyName(Defaults.FrameworkFile(meta.Name.Name!)!).Version;
        if (meta.Name.Version > runtime)
            throw new Exception($"cannot load '{meta.Dll}': '{meta.Name.Name}' always resolves to the default context, " +
                                $"whose copy is {runtime} (older than {meta.Name.Version})");
    }

    // 临时加载一个程序集，不保存到缓存; 名册里有同名的也不管(热更第一步: 加载新程序集等场景)。
    // 归 Default 的(文件本身归 Default, 或名字在 TPA 清单里)只能拿 Default 那份, 不能并排装新的, 见 LoadFromDefault
    private static (Metadata, Assembly) LoadFromFile(string file)
    {
        file = Paths.Absolute(file);
        using var stream = File.OpenRead(file);
        var meta = Metadata.ReadFromStream(file, stream, false);
        var asm = Defaults.Taken(file) || Defaults.IsFrameworkName(meta.Name.Name!)
            ? LoadFromDefault(meta)
            : LoadFromStream(meta, stream);
        return (meta, asm);
    }

    // 交给 Default 装: 拿回来的必须就是这份内容(MVID 相同), 对不上(Default 那份是另一次编译、另一份内容)就报错;
    // 名字在 TPA 清单里、版本比 TPA 那份高的 Default 直接装不了, 先按版本报清楚
    private static Assembly LoadFromDefault(Metadata meta)
    {
        if (Defaults.IsFrameworkName(meta.Name.Name!)) NotNewerThanDefault(meta);

        Assembly asm;
        try
        {
            asm = Defaults.LoadAssembly(meta.Dll);
        }
        catch (FileLoadException e)
        {
            throw SideBySide(meta, e);
        }

        return asm.ManifestModule.ModuleVersionId == meta.Guid ? asm : throw SideBySide(meta, null);
    }

    private static Exception SideBySide(Metadata meta, Exception? inner)
    {
        return new Exception(
            $"cannot load '{meta.Dll}' side by side: '{meta.Name.Name}' belongs to the default context", inner);
    }

    private static Assembly LoadFromStream(Metadata meta, FileStream stream)
    {
        var alc = new AssemblyContext(meta);
        Assembly assembly;
        try
        {
            stream.Position = 0;
            assembly = alc.LoadFromStream(stream);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{meta.Dll}'", e);
        }

        return assembly;
    }

    // 按程序集名(不是文件名)查现役表; 不在表里给 null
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
        lock (Gate)
        {
            AssemblyCache.Clear();
            Metadata.Clear();
        }
    }
}
