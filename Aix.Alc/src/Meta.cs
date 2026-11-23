using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Alc;

// 一个 dll 的元数据事实: 叫什么(Name)、文件在哪(File)、引用了谁(Refs)
// Name 是身份键(名册、装载顺序、上行依赖全按它); File 只是装载入口, 文件改名身份不变;
// Refs 是元数据引用表原样(含名单外的环境件), 装载对账(Audit)拿它判缺没缺
public sealed record Meta(
    // assembly 对象上的 Name, 不是文件名
    string Name,

    // csproj 里的 <AssemblyVersion>(或 [assembly: AssemblyVersion])
    Version Version,

    // Module Version Id: 编译器每次编译现生成的一个 GUID
    Guid Mvid,

    // assembly 对应的文件路径
    string File,

    // MetadataLoadContext 加载的 metadata assembly
    // 只能用来获取基本数据，不能用来做类型创建等事情
    // Assembly MetadataAssembly,

    // assembly 的直接依赖
    string[] Refs)
{
    public bool Equals(Meta? other)
    {
        return other is not null
               && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
               && Mvid == other.Mvid;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name), Mvid);
    }

    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Meta Read(string file)
    {
        if (!Path.IsPathFullyQualified(file))
            throw new Exception($"assembly path is not absolute: '{file}'");
        file = Path.GetFullPath(file);

        try
        {
            using var fs = System.IO.File.OpenRead(file);
            using var pe = new PEReader(fs);

            return !pe.HasMetadata
                ? throw new Exception($"no metadata found(maybe it is a native dll?), file:'{file}'")
                : Read(pe, file);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to read assembly metadata '{file}'", e);
        }
    }

    // 在已打开的 PEReader 上读出 Meta, 与 Read(file) 同一套解析:
    // 扫描分类那边文件已经打开了, 不为读元数据再开第二遍
    internal static Meta Read(PEReader pe, string file)
    {
        var meta = pe.GetMetadataReader();

        // 自名以程序集内部元数据为准, 不看文件名(文件改名装载照常)
        var def = meta.GetAssemblyDefinition();
        var name = meta.GetString(def.Name)!;
        var version = def.Version;
        var mvid = meta.GetGuid(meta.GetModuleDefinition().Mvid);

        // 引用表元数据原样, 不过滤: 名单外的名字由装载对账(Audit)兜底
        var refs = meta.AssemblyReferences
            .Select(meta.GetAssemblyReference)
            .Select(r => meta.GetString(r.Name))
            .ToArray();

        return new Meta(name, version, mvid, file, refs);
    }
}
