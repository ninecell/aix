using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Utils;

namespace Aix.Alc;

public partial record Metadata
{
    // 按绝对路径读取一个托管程序集。只解析文件内容，不执行代码，也不修改登记表。
    internal static Metadata Read(string file)
    {
        file = Paths.Absolute(file);
        var bytes = File.ReadAllBytes(file);
        using var stream = new MemoryStream(bytes, false);
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata) throw new NoMetadataException(file);

            var reader = pe.GetMetadataReader();
            var def = reader.GetAssemblyDefinition();

            // 按程序集声明的语种识别卫星资源，不能只看文件名。
            var culture = reader.GetString(def.Culture);
            return culture.Length > 0
                ? throw new SatelliteAssemblyException(file, culture)
                : new Metadata(file, bytes, reader, def);
        }
        catch (BadImageFormatException e)
        {
            throw new BadImageFormatException($"invalid assembly '{file}'", e);
        }
        catch (Exception e) when (e is not (NoMetadataException or SatelliteAssemblyException))
        {
            throw new Exception($"failed to load assembly '{file}'", e);
        }
    }
}
