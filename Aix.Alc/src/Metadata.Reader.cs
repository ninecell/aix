using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Utils;

namespace Aix.Alc;

public partial record Metadata
{
    // 从指定文件读取程序集的元数据和原始字节。
    // 注意：只接受托管程序集的绝对路径，原生库和卫星资源程序集会分别抛出对应异常。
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

            // 文件名未必以 .resources.dll 结尾，因此按声明的语种识别卫星资源程序集。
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
