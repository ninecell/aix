using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Assemblies;

// App Level 的 AssemblyLoadContext
// 每个 app 侧的 dll 一个 ALC
// name: 程序集名(取自 dll 元数据, 非文件名)
// LoadContext 被调用到的时机，以 A.dll 依赖 B.dll 为例:
// 当 A.dll 中的模块 A，第一次调用到 B.dll 中的模块 B 时
// 会从 A.dll 所属的 ALC 中去查找是否有模块 B，如果找到就返回模块 B
// 如果没找到(返回 null) 则在 Default ALC 中去找
// 找到就返回，找不到就报错
internal class AppAssemblyContext(Meta meta) : AssemblyLoadContext(meta.Name, true)
{
    private readonly Dictionary<string, Assembly> _refs = new();

    // 向当前 LC 中注册本模块引用的其他模块的 assembly
    // name: 目标模块的 assembly.Name
    // asm: 目标模所在的 Assembly 对象
    internal void AddRef(string name, Assembly asm)
    {
        _refs.Add(name, asm);
    }

    // 从本 ALC 中查找程序集。查不到时, 返回 null 交默认 ALC
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        return _refs.GetValueOrDefault(assemblyName.Name!);
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void Drop()
    {
        throw new NotImplementedException();
    }
}
