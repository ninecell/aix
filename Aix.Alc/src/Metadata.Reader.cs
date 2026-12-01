using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Utils;

namespace Aix.Alc;

public partial record Metadata
{
    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Metadata Read(string file, bool? cache = true)
    {
        file = Paths.Absolute(file);
        using var stream = File.OpenRead(file);
        return ReadFromStream(file, stream, cache != false);
    }

    // 读取普通托管程序集的元数据。以下两种不是坏文件, 用专门的异常告知, 由调用方决定是否跳过:
    // 没有元数据(原生 dll) -> NoMetadataException; 带语种的卫星资源件 -> SatelliteAssemblyException
    internal static Metadata ReadFromStream(string file, FileStream stream, bool? cache = true)
    {
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata) throw new NoMetadataException(file);

            var reader = pe.GetMetadataReader();
            var guid = reader.GetGuid(reader.GetModuleDefinition().Mvid);
            var def = reader.GetAssemblyDefinition();

            // 卫星资源件按元数据里的原始语种字符串识别, 不看文件名(普通程序集也可能叫 XX.Resources)。
            // 在构造 AssemblyName 之前判断: 带语种的 AssemblyName 要创建 CultureInfo, 跳过卫星件不依赖是否允许创建语种
            var culture = reader.GetString(def.Culture);
            if (culture.Length > 0) throw new SatelliteAssemblyException(file, culture);

            var name = def.GetAssemblyName();
            AssemblyName[] refs =
            [
                .. reader.AssemblyReferences.Select(h
                    => reader.GetAssemblyReference(h).GetAssemblyName())
            ];

            var meta = new Metadata(file, name, guid)
            {
                Refs = refs
            };

            if (cache == true) AddMeta(meta);
            return meta;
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
