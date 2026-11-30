using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Aix.Alc;

public partial record Metadata
{
    // 读元数据: 原生 dll(没有元数据)不算问题, 直接略过; 读不出的(坏文件/读不了)只跳过它自己
    private static List<Metadata> ReadAll(IEnumerable<string> files)
    {
        var problems = new List<string>();
        var metas = new List<Metadata>();
        foreach (var file in files)
            try
            {
                var m = Read(file, false);
                if (m != null) metas.Add(m);
            }
            catch (Exception e)
            {
                problems.Add($"cannot read assembly '{file}' (skipped): {(e.InnerException ?? e).Message}");
            }

        return problems.Count > 0 ? throw new Exception($"{string.Join("\n", problems)}") : metas;
    }

    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Metadata? Read(string file, bool? strict = true)
    {
        if (!Path.IsPathFullyQualified(file))
            throw new Exception($"assembly path is not absolute: '{file}'");
        file = Path.GetFullPath(file);

        var image = File.ReadAllBytes(file);
        return ReadFromStream(file, image, strict != false);
    }

    // strict = true: 没有 metadata 时报错
    internal static Metadata? ReadFromStream(string file, byte[] image, bool strict, bool? cache = true)
    {
        try
        {
            using var pe = new PEReader(ImmutableCollectionsMarshal.AsImmutableArray(image));
            if (!pe.HasMetadata)
                return strict
                    ? throw new Exception($"no metadata found(native dll?), file:'{file}'")
                    : null;

            var assembly = _loader.LoadFromByteArray(image);
            var metadata = new Metadata(file, assembly)
            {
                CultureResource = CultureResource.Read(assembly)
            };
            if (cache == true) AddMeta(metadata);

            return metadata;
        }
        catch (BadImageFormatException e)
        {
            throw new BadImageFormatException($"invalid assembly '{file}'", e);
        }
    }
}
