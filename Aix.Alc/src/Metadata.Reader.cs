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
        var bytes = File.ReadAllBytes(file);
        using var stream = new MemoryStream(bytes, writable: false);
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata) throw new NoMetadataException(file);

            var reader = pe.GetMetadataReader();
            var def = reader.GetAssemblyDefinition();

            // 卫星资源件按元数据里的原始语种字符串识别, 不看文件名(普通程序集也可能叫 XX.Resources)。
            // 在构造 AssemblyName 之前判断: 带语种的 AssemblyName 要创建 CultureInfo, 跳过卫星件不依赖是否允许创建语种
            var culture = reader.GetString(def.Culture);
            if (culture.Length > 0) throw new SatelliteAssemblyException(file, culture);

            var meta = new Metadata(file, bytes, reader, def);
            return cache == false ? meta : AddMeta(meta);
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

    // 读程序集级的 [Reloadable(...)]; 没标的按可热更算
    private static bool ReadReloadable(MetadataReader reader, AssemblyDefinition def)
    {
        foreach (var blob in from handle in def.GetCustomAttributes()
                 select reader.GetCustomAttribute(handle)
                 into attr
                 where IsReloadable(reader, attr.Constructor)
                 select reader.GetBlobReader(attr.Value))
        {
            blob.ReadUInt16();
            return blob.ReadBoolean();
        }

        return true;
    }

    // 只读声明，不为识别注解把 Aix.Core 引入默认装载环境。
    private static bool IsReloadable(MetadataReader reader, EntityHandle ctor)
    {
        if (ctor.Kind != HandleKind.MemberReference) return false;
        var parent = reader.GetMemberReference((MemberReferenceHandle)ctor).Parent;
        if (parent.Kind != HandleKind.TypeReference) return false;
        var type = reader.GetTypeReference((TypeReferenceHandle)parent);
        if (type.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;
        var reference = reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
        return reader.StringComparer.Equals(reference.Name, "Aix.Core")
               && reader.StringComparer.Equals(type.Namespace, "Aix.Core")
               && reader.StringComparer.Equals(type.Name, "ReloadableAttribute");
    }
}
