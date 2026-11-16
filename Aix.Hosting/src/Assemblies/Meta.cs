using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Hosting.Assemblies;

// 一个 dll 的元数据事实: 叫什么(Name)、文件在哪(File)、引用了谁(Refs)
// Name 是身份键(名册、装载顺序、上行闭包全按它); File 只是装载入口, 文件改名身份不变;
// Refs 是元数据引用表原样(含名单外的环境件), 装载对账(Audit)拿它判缺没缺
internal sealed record Meta(
    // assembly 对象上的 Name, 不是文件名
    string Name,
    // assembly 对应的文件路径
    string File,
    // assembly 的依赖(全)
    string[] Refs)
{
    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Meta Read(string file)
    {
        if (!Path.IsPathFullyQualified(file))
            throw new Exception($"assembly path is not absolute: '{file}'");
        file = Path.GetFullPath(file);

        try
        {
            using var fs = System.IO.File.OpenRead(file);
            using var pe = new PEReader(fs);
            var meta = pe.GetMetadataReader();

            // 自名以程序集内部元数据为准, 不看文件名(文件改名装载照常)
            var def = meta.GetAssemblyDefinition();
            var name = meta.GetString(def.Name)!;

            // 引用表元数据原样, 不过滤: 名单外的名字由装载对账(Audit)兜底
            var refs = meta.AssemblyReferences
                .Select(meta.GetAssemblyReference)
                .Select(r => meta.GetString(r.Name))
                .ToArray();

            return new Meta(name, file, refs);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to read assembly metadata '{file}'", e);
        }
    }
}
