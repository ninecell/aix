using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Runtime.Loader;

namespace Aix.Alc;

// 每个主程序集只保留它声明的默认资源, 不把临时版本的资源放进现役名册。
// 主构造参数在 Resolve 中使用, 会由编译器保存为实例状态:
// resource 是选定卫星件的元数据(不是主程序集), 用来核对名称和语种;
// assembly 是已装载的卫星件, 由所属主程序集的加载上下文持有以重复响应资源请求;
// 卫星件使用独立的可卸载上下文, 实际回收仍取决于相关引用释放和垃圾回收, 不是随主程序集同步卸载
internal sealed class DefaultResources(Metadata resource, Assembly assembly)
{
    // 扫描阶段只检查文件身份和资源区范围, 返回后不持有文件, 也不装载资源。
    // 这不是完整的运行时兼容性检查; CLR(Common Language Runtime) 能否装载由 Prepare 验证
    internal static void Check(Metadata owner)
    {
        if (owner.FallbackLocation == UltimateResourceFallbackLocation.Satellite) Read(owner, false);
    }

    // 外置的默认资源在主程序集装载前验证并装好, 不把坏文件留到第一次取文本时才报错。
    // 默认资源在主 DLL 内时返回 null, 表示无需附加卫星件, 不是资源缺失
    internal static DefaultResources? Prepare(Metadata owner)
    {
        return owner.FallbackLocation == UltimateResourceFallbackLocation.Satellite ? Read(owner, true) : null;
    }

    // 两个入口共用校验过程: load=false 只检查, load=true 继续装载。
    // 元数据、资源区和装载都使用同一次打开的文件, 避免重新开文件时读到另一版; 报错带上主 DLL、语种和资源路径
    private static DefaultResources? Read(Metadata owner, bool load)
    {
        var file = ResourcePath(owner);
        try
        {
            using var stream = File.OpenRead(file);
            var resource = Metadata.Read(file, stream)
                           ?? throw new BadImageFormatException("resource file has no assembly metadata");
            Verify(owner, resource);
            VerifyImage(stream);
            return load ? new DefaultResources(resource, Load(resource, stream)) : null;
        }
        catch (Exception e)
        {
            throw new Exception(
                $"invalid default resources for '{owner.File}', culture '{owner.NeutralCulture}', file '{file}': {e.Message}", e);
        }
    }

    // 按标准卫星件布局定位:主 DLL 所在目录/声明语种/程序集名.resources.dll。
    // 名字取程序集内部名称, 不取主 DLL 文件名, 因此主 DLL 改文件名不影响资源归属
    private static string ResourcePath(Metadata owner)
    {
        // 主程序集是全路径文件, 一定有所在目录; 流装载后 Assembly.Location 为空, 不能用它找资源
        var root = Path.GetDirectoryName(owner.File)!;
        return Path.Combine(root, owner.NeutralCulture, $"{owner.Name}.resources.dll");
    }

    // 路径对了不代表文件内容正确, 必须核对文件内部声明的程序集名和语种。
    // 这里不额外制定主库与卫星件的版本匹配规则
    private static void Verify(Metadata owner, Metadata resource)
    {
        if (!string.Equals(resource.Name, $"{owner.Name}.resources", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(resource.Culture, owner.NeutralCulture, StringComparison.OrdinalIgnoreCase))
            throw new BadImageFormatException(
                $"expected '{owner.Name}.resources', culture '{owner.NeutralCulture}', " +
                $"found '{resource.Name}', culture '{resource.Culture}'");
    }

    // 元数据能读不代表资源区完好: 检查资源目录和每个内嵌资源的范围, 不执行资源中的对象反序列化
    private static void VerifyImage(FileStream stream)
    {
        using (var pe = new PEReader(stream, PEStreamOptions.LeaveOpen))
        {
            var header = pe.PEHeaders.CorHeader ?? throw new BadImageFormatException("missing CLR header");
            var directory = header.ResourcesDirectory;
            if (directory.RelativeVirtualAddress <= 0 || directory.Size <= 0)
                throw new BadImageFormatException("missing managed resource data");
            var section = pe.GetSectionData(directory.RelativeVirtualAddress);
            if (directory.Size > section.Length)
                throw new BadImageFormatException("managed resource directory is outside the image");
            var reader = pe.GetMetadataReader();
            foreach (var handle in reader.ManifestResources)
            {
                var entry = reader.GetManifestResource(handle);
                // Implementation 非空表示资源位于其他文件或程序集, 不能把它的偏移当成本文件资源区的偏移
                if (!entry.Implementation.IsNil) continue;
                // 内嵌资源是四字节长度加正文, 两部分都必须落在声明的资源区内
                if (entry.Offset < 0 || entry.Offset > directory.Size - sizeof(uint))
                    throw new BadImageFormatException("managed resource offset is outside the resource directory");
                var data = section.GetReader((int)entry.Offset, directory.Size - (int)entry.Offset);
                if (data.ReadUInt32() > data.RemainingBytes)
                    throw new BadImageFormatException("managed resource data is truncated");
            }
        }

        // PEReader 移动过流位置, 后面的 LoadFromStream 必须从开头读取完整文件
        stream.Position = 0;
    }

    // 卫星件也有独立的可卸载 ALC(AssemblyLoadContext), 不借 Default, 不进入全局 AssemblyCache。
    // 新旧主程序集各持有自己的资源实例; 装载失败时请求释放刚创建的上下文
    private static Assembly Load(Metadata resource, FileStream stream)
    {
        var context = new AssemblyLoadContext($"{resource.Name}/{resource.Culture}", isCollectible: true);
        try
        {
            return context.LoadFromStream(stream);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    // 只响应所选卫星件的名称和语种, 不能把默认语种冒充请求的另一种语言。
    // 不匹配返回 null, 由 ResourceManager 按正常规则继续回退到默认资源
    internal Assembly? Resolve(AssemblyName requested)
    {
        return string.Equals(requested.Name, resource.Name, StringComparison.OrdinalIgnoreCase)
               && string.Equals(requested.CultureName, resource.Culture, StringComparison.OrdinalIgnoreCase)
            ? assembly
            : null;
    }
}
