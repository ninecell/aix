using System.Reflection;
using System.Resources;

namespace Aix.Alc;

// assembly metadata
// metadata 存在的价值主要在于:
// 让系统在启动过程中，无需真的去加载所有程序集，而只是读取程序集的 metadata
// 将程序集加载的阶段放到具体节点的启动流程中，从而为热更提供最底层的支持
// 注意: metadata 中的 Assembly 对象是一个影子对象
//      不能用它里面包含的类来进行创建实例等操作，会报错
public sealed partial record Metadata(string Dll, Assembly Assembly)
{
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;

    // 程序集名
    public string Name => Assembly.GetName().Name ?? throw new Exception($"Assembly name is null:{Dll}");

    // 程序集版本号(在 .csproj 中定义的版本号)
    public Version? Version => Assembly.GetName().Version;

    // 程序集唯一标志，每次打包都不一样
    public Guid Guid => Assembly.ManifestModule.ModuleVersionId;

    // 程序集引用的其他程序集
    public string?[] Refs => [.. Assembly.GetReferencedAssemblies().Select(r => r.Name)];

    // 程序集的语言包信息
    internal CultureResource CultureResource { get; private init; } = null!;


    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Name, other.Name, NoCase)
               && Guid == other.Guid;
    }

    // 按标准卫星件布局定位:主 DLL 所在目录/声明语种/程序集名.resources.dll。
    // 名字取程序集内部名称, 不取主 DLL 文件名, 因此主 DLL 改文件名不影响资源归属
    internal string ResourcePath()
    {
        // 主程序集是全路径文件, 一定有所在目录; 流装载后 Assembly.Location 为空, 不能用它找资源
        var root = Path.GetDirectoryName(Dll)!;
        return Path.Combine(root, CultureResource.Culture, $"{Name}.resources.dll");
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name), Guid);
    }
}
