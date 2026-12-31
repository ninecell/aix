using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

/// <summary>保存读取时的程序集文件内容和元数据，供类型查询和独立装载环境复用。</summary>
public sealed partial record AssemblyImage
{
    // 读取文件时保存的原始字节，供类型扫描和实际装载复用。
    private readonly byte[] _bytes;

    // 从程序集声明中提取名称、模块版本标识和引用列表。
    private AssemblyImage(string file, byte[] bytes, MetadataReader reader, AssemblyDefinition definition)
    {
        Dll = file;
        _bytes = bytes;
        Mvid = reader.GetGuid(reader.GetModuleDefinition().Mvid);
        Identity = definition.GetAssemblyNameInfo();
        Refs = [.. reader.AssemblyReferences.Select(h => reader.GetAssemblyReference(h).GetAssemblyNameInfo())];
        Forwarders = ReadForwarders(reader, file);
        _attributes = ReadAttributes(reader);
    }

    // 程序集文件在读取时的绝对路径。
    public string Dll { get; }

    // 编译器写入的模块版本标识，不是文件内容的校验值。
    public Guid Mvid { get; }

    // 程序集声明的名称、版本、语种和公钥等信息。
    // 说明：修改返回的 AssemblyName 不会影响这份元数据。
    public AssemblyName Name => Identity.ToAssemblyName();
    // 文件中声明的程序集标识，供装载时核对。
    internal AssemblyNameInfo Identity { get; }

    // 程序集声明的直接依赖，不指定各依赖实际使用的文件。
    internal ImmutableArray<AssemblyNameInfo> Refs { get; }

    // 打开程序集原始内容的只读流。每次调用返回的流都有独立的读取位置。
    internal Stream OpenStream() => new MemoryStream(_bytes, writable: false);
    // 比较两个程序集文件的字节是否完全相同。
    internal bool SameContent(AssemblyImage other) => _bytes.AsSpan().SequenceEqual(other._bytes);

    // 判断程序集全名和模块版本标识是否都相同。
    // 说明：相等不代表文件字节完全相同；逐字节比较使用 SameContent。
    public bool Equals(AssemblyImage? other)
    {
        return other is not null
               && string.Equals(Identity.FullName, other.Identity.FullName, StringComparison.OrdinalIgnoreCase)
               && Mvid == other.Mvid;
    }

    // 根据程序集全名和模块版本标识计算哈希值。
    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Identity.FullName), Mvid);
    }
}

// 文件中没有托管元数据时抛出的异常。
public sealed class NoMetadataException(string file) : AlcException($"No metadata found in assembly: '{file}'.")
{
    // 缺少托管元数据的文件路径。
    public string FilePath { get; } = file;
}

// 将卫星资源程序集当作普通程序集读取时抛出的异常。
public sealed class SatelliteAssemblyException(string file, string culture)
    : AlcException($"Satellite assembly (culture '{culture}') cannot be used on its own: '{file}'.")
{
    // 卫星资源程序集的文件路径。
    public string FilePath { get; } = file;
    // 卫星资源程序集声明的语种，例如 zh-CN。
    public string Culture { get; } = culture;
}
