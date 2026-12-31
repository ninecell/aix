using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Alc;

public sealed partial record AssemblyImage
{
    // 本文件声明的顶层类型转发目标。只记录原始程序集名，不保存解析出的类型。
    internal IReadOnlyDictionary<(string Namespace, string Name), string>? Forwarders { get; }

    // 只读取默认程序集的转发表，不为它建立业务声明索引，也不保留文件内容。
    internal static IReadOnlyDictionary<(string, string), string>? ReadForwarders(string file)
    {
        using var stream = File.OpenRead(file);
        using var pe = new PEReader(stream, PEStreamOptions.PrefetchMetadata);
        return ReadForwarders(pe.GetMetadataReader(), file);
    }

    // 按命名空间和类型名称索引转发记录，与普通程序集引用分开。
    private static Dictionary<(string, string), string>? ReadForwarders(MetadataReader reader, string file)
    {
        Dictionary<(string, string), string>? forwarders = null;
        foreach (var handle in reader.ExportedTypes)
        {
            var type = reader.GetExportedType(handle);
            // 嵌套类型随外层类型一起转发，其他模块中的定义不是跨程序集转发。
            if (!type.IsForwarder || type.Implementation.Kind != HandleKind.AssemblyReference) continue;
            if (type.Implementation.IsNil) throw new BadImageFormatException($"Invalid type forwarder: {file}");
            var reference = reader.GetAssemblyReference((AssemblyReferenceHandle)type.Implementation);
            var key = (reader.GetString(type.Namespace), reader.GetString(type.Name));
            forwarders ??= [];
            if (!forwarders.TryAdd(key, reader.GetString(reference.Name)))
                throw new BadImageFormatException($"Duplicate type forwarder: {key} in {file}");
        }
        return forwarders;
    }
}
