using System.Reflection;
using System.Runtime.Loader;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Alc;

// App Level 的 AssemblyLoadContext
// 每个 app 侧的 dll 一个 ALC
// name: 程序集名(取自 dll 元数据, 非文件名)
// LoadContext 被调用到的时机，以 A.dll 依赖 B.dll 为例:
// 当 A.dll 中的模块 A，第一次调用到 B.dll 中的模块 B 时
// 会从 A.dll 所属的 ALC 中去查找是否有模块 B，如果找到就返回模块 B
// 如果没找到(返回 null) 则在 Default ALC 中去找
// 找到就返回，找不到就报错
public class AssemblyContext(Metadata meta) : AssemblyLoadContext(meta.Name.Name!, true)
{
    // 从本 ALC 中查找程序集。查不到时, 返回 null 交默认 ALC
    protected override Assembly? Load(AssemblyName name)
    {
        // 带语种的请求(卫星资源件)不查名册: 名册里只有不带语种的程序集, 按名字查(不区分大小写)
        // 可能把同名的普通程序集(如 X.Resources)错当成 X 的卫星件; 交给运行时按它自己的规则处理
        if (!string.IsNullOrEmpty(name.CultureName)) return null;

        // 名字在 TPA 清单里的直接交给 Default 按名字解析(落到 TPA 那份, 版本够不够也由它判):
        // 不经名册, 免得名册里 TPA 那个文件按路径装时跳过版本检查
        if (Defaults.IsFrameworkName(name.Name!)) return null;

        var m = Metadata.Get(name.Name!);
        // 没有 metadata 的交给 Default ALC 加载
        return m is null ? null : Alc.Assemblies.Require(m.Dll);
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void Drop()
    {
        throw new NotImplementedException();
    }
}
