using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Logging;
using Aix.Utils;
using Microsoft.Extensions.Logging;

namespace Aix.Alc;

public partial class Assemblies
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 现役表的锁: 现役表是普通字典, 读写一律在这把锁里; 装载段(RequireAndCache)整段持有它,
    // 并发 Require 在这里排成一路, 同一个程序集不会装出两份
    private static readonly Lock Gate = new();

    // 现役表: 经 Require 装进自己 ALC（AssemblyLoadContext）的程序集(按程序集名); 交给 Default 的、Load 临时装的都不进表
    private static readonly Dictionary<string, Assembly> AssemblyCache = new(NoCase);


    // 按文件装载: aix 自己和 .NET 自带的那个文件(归 Default)交给 Default, 不进现役表;
    // 其余必须已在名册里(没有就报错): 现役表里已有就直接返回; 没有就先核对 MVID（Module Version ID）,
    // 确认扫描之后文件没被换过, 再装进它自己的 ALC、记进现役表
    private static Assembly RequireAndCache(string file)
    {
        file = Paths.Absolute(file);
        lock (Gate)
        {
            if (Defaults.Taken(file)) return Defaults.LoadAssembly(file);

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

    // 临时加载一个程序集，不保存到缓存; 名册里有同名的也不管(热更第一步: 加载新程序集等场景)。
    // aix 自己和 .NET 自带的程序集(文件归 Default, 或名字在 TPA 清单里)不能热更, 也就不能这样加载, 直接报错
    private static (Metadata, Assembly) LoadFromFile(string file)
    {
        file = Paths.Absolute(file);
        using var stream = File.OpenRead(file);
        var meta = Metadata.ReadFromStream(file, stream, false);
        if (Defaults.Taken(file) || Defaults.IsFrameworkName(meta.Name.Name!))
            throw new Exception(
                $"cannot load '{file}': '{meta.Name.Name}' is part of aix or .NET itself and cannot be hot-updated");
        return (meta, LoadFromStream(meta, stream));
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
