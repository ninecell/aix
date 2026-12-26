using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

// 一个程序集的文件内容和元数据。读取和装载用同一份字节，不保存运行中的 Assembly。
public sealed partial record Metadata
{
    private readonly byte[] _bytes;

    private Metadata(string file, byte[] bytes, MetadataReader reader, AssemblyDefinition definition)
    {
        Dll = file;
        _bytes = bytes;
        Guid = reader.GetGuid(reader.GetModuleDefinition().Mvid);
        Identity = definition.GetAssemblyNameInfo();
        Refs = [.. reader.AssemblyReferences.Select(h => reader.GetAssemblyReference(h).GetAssemblyNameInfo())];
    }

    // 读取时的绝对路径。文件被替换后，这份记录仍然对应原来的内容。
    public string Dll { get; }

    // 编译器写入的模块版本标识，不是文件内容的校验值。
    public Guid Guid { get; }

    // 声明和直接引用都不可变。只有交给运行时或调用方时才创建可改的 AssemblyName。
    public AssemblyName Name => Identity.ToAssemblyName();
    internal AssemblyNameInfo Identity { get; }

    // 文件里声明的直接依赖。具体用哪个版本，由装载计划决定。
    internal ImmutableArray<AssemblyNameInfo> Refs { get; }

    // 每个读取者有自己的流和读取位置，不需要复制文件内容。
    internal Stream OpenStream() => new MemoryStream(_bytes, writable: false);
    internal bool SameContent(Metadata other) => _bytes.AsSpan().SequenceEqual(other._bytes);

    // 相等只比较程序集全名和模块版本标识。要确认文件内容完全相同，用 SameContent。
    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Identity.FullName, other.Identity.FullName, StringComparison.OrdinalIgnoreCase)
               && Guid == other.Guid;
    }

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
