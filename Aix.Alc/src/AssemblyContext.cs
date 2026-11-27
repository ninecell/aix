using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// App Level 的 AssemblyLoadContext
// 每个 app 侧的 dll 一个 ALC
// name: 程序集名(取自 dll 元数据, 非文件名)
// LoadContext 被调用到的时机，以 A.dll 依赖 B.dll 为例:
// 当 A.dll 中的模块 A，第一次调用到 B.dll 中的模块 B 时
// 会从 A.dll 所属的 ALC 中去查找是否有模块 B，如果找到就返回模块 B
// 如果没找到(返回 null) 则在 Default ALC 中去找
// 找到就返回，找不到就报错
public class AssemblyContext : AssemblyLoadContext
{
    private readonly string _resourceName;
    private readonly DefaultResources? _resources;

    public AssemblyContext(Metadata meta) : base(meta.Name, true)
    {
        _resourceName = $"{meta.Name}.resources";
        _resources = DefaultResources.Prepare(meta);
    }

    // 从本 ALC 中查找程序集。查不到时, 返回 null 交默认 ALC
    protected override Assembly? Load(AssemblyName name)
    {
        // 自己的资源不能按简单名借别的版本; 非默认语种由 ResourceManager 继续回退
        if (string.Equals(name.Name, _resourceName, StringComparison.OrdinalIgnoreCase))
            return _resources?.Resolve(name);
        if (!string.IsNullOrEmpty(name.CultureName)) return null;

        var m = Registry.GetMeta(name.Name!);
        // 在 aix 启动时就会为给定目录下所有程序集建立 metadata 信息
        // 如果在这里没找到 metadata 则说明要加载的程序集不在当前目录中
        // 交给 default ALC 处理
        return m is null ? null : Registry.Require(m.File);
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void Drop()
    {
        throw new NotImplementedException();
    }
}
