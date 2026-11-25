using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Alc;

// assembly metadata

public sealed record Metadata(
    // 文件路径
    string File,
    // 程序集名
    string Name,
    // 程序集版本号(在 .csproj 中定义的版本号)
    Version Version,
    // 程序集唯一标志，每次打包都不一样
    Guid Guid,
    // 程序集引用的其他程序集
    string[] Refs
)
{
    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
               && Guid == other.Guid;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name), Guid);
    }


    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Metadata Read(string file)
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
    internal static Metadata Read(PEReader pe, string file)
    {
        var meta = pe.GetMetadataReader();

        // 自名以程序集内部元数据为准, 不看文件名(文件改名装载照常)
        var def = meta.GetAssemblyDefinition();
        var name = meta.GetString(def.Name)!;
        var version = def.Version;
        var guid = meta.GetGuid(meta.GetModuleDefinition().Mvid);

        // 引用表元数据原样, 不过滤: 名单外的名字由装载对账(Audit)兜底
        var refs = meta.AssemblyReferences
            .Select(meta.GetAssemblyReference)
            .Select(r => meta.GetString(r.Name))
            .ToArray();

        return new Metadata(file, name, version, guid, refs);
    }
}
