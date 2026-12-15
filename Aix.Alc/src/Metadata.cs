using System.Reflection;

namespace Aix.Alc;

// assembly metadata
// metadata 存在的价值主要在于:
// 让系统在启动过程中，无需真的去加载所有程序集，而只是读取程序集的 metadata
// 将程序集加载的阶段放到具体节点的启动流程中，从而为热更提供最底层的支持
// 注意: metadata 只存文件路径和从文件里读出的值(程序集名、模块编号、引用的程序集), 不持有 Assembly 对象;
//      要用程序集里的类型, 得先经 Assemblies.Require 装载
public sealed partial record Metadata(
    // 程序集路径
    string Dll,
    // 程序集名称(包含了 Name, Version 等信息)
    AssemblyName Name,
    // 模块编号 MVID（Module Version ID）: 编译时写进 dll; 内容不同的编译产物 MVID 不同, 确定性编译下内容相同则 MVID 相同
    Guid Guid,
    // 是否可热更
    bool Reloadable
)
{
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;


    // 程序集引用的其他程序集
    internal IReadOnlyList<AssemblyName> Refs { get; private init; } = [];

    // 登记相等 = 同一个程序集身份 + 同一份编译产物(MVID 相同)。
    // AssemblyName 没有按内容比较的 Equals(只比引用), 身份按全名比较: 含简单名、版本、语种、公钥令牌,
    // 不区分大小写(与名册查名同口径)
    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Name.FullName, other.Name.FullName, NoCase)
               && Guid == other.Guid;
    }

    // 与 Equals 同一口径: 全名不区分大小写 + MVID
    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name.FullName), Guid);
    }
}

public sealed class NoMetadataException(string file) : Exception($"No metadata found in assembly: '{file}'.")
{
    public string FilePath { get; } = file;
}

// 卫星资源件不能当普通程序集单独读取、登记或装载: aix 运行在全球化固定模式下, 不使用按语种区分的资源
public sealed class SatelliteAssemblyException(string file, string culture)
    : Exception($"Satellite assembly (culture '{culture}') cannot be used on its own: '{file}'.")
{
    public string FilePath { get; } = file;
    public string Culture { get; } = culture;
}
