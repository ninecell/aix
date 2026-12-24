using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

// 元数据和装载用的是同一份文件内容，不持有运行中的 Assembly。
public sealed partial record Metadata
{
    private readonly byte[] _bytes;

    private Metadata(string file, byte[] bytes, MetadataReader reader, AssemblyDefinition definition)
    {
        Dll = file;
        _bytes = bytes;
        Guid = reader.GetGuid(reader.GetModuleDefinition().Mvid);
        Identity = definition.GetAssemblyNameInfo();
        Reloadable = ReadReloadable(reader, definition);
        Refs = [.. reader.AssemblyReferences.Select(h => reader.GetAssemblyReference(h).GetAssemblyNameInfo())];
    }

    public string Dll { get; }
    public Guid Guid { get; }
    public bool Reloadable { get; }

    // 声明和直接引用都不可变。只有交给运行时或调用方时才创建可改的 AssemblyName。
    public AssemblyName Name => Identity.ToAssemblyName();
    internal AssemblyNameInfo Identity { get; }
    internal ImmutableArray<AssemblyNameInfo> Refs { get; }

    internal Stream OpenStream() => new MemoryStream(_bytes, writable: false);
    internal bool SameContent(Metadata other) => _bytes.AsSpan().SequenceEqual(other._bytes);

    // 登记相等 = 同一个程序集身份 + 同一份编译产物(MVID 相同)。
    // AssemblyName 没有按内容比较的 Equals(只比引用), 身份按全名比较: 含简单名、版本、语种、公钥令牌,
    // 不区分大小写(与名册查名同口径)
    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Identity.FullName, other.Identity.FullName, StringComparison.OrdinalIgnoreCase)
               && Guid == other.Guid;
    }

    // 与 Equals 同一口径: 全名不区分大小写 + MVID
    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Identity.FullName), Guid);
    }
}

public sealed class NoMetadataException(string file) : Exception($"No metadata found in assembly: '{file}'.")
{
    public string FilePath { get; } = file;
}

// 卫星资源件不能当普通程序集单独读取、登记或装载: aix 运行在全球化固定模式下, 不使用按语种区分的资源
public sealed class SatelliteAssemblyException(string file, string culture)
    : Exception($"Satellite assembly (culture '{culture}') cannot be used on its own: '{file}'.")
{
    public string FilePath { get; } = file;
    public string Culture { get; } = culture;
}
