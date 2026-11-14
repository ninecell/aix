using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Loading;

// 一个 dll 一个 ALC: 名字就是 dll 名, 解析依赖只查创建时冻结的名册快照, 查不到交默认 ALC
// 快照纪律(alclab PerDll 实测): 旧世界的 ALC 永远解析到旧实例, 名册翻新不影响已创建的 ALC;
// 退役时必须 DropSnapshot——快照本身钉着下层程序集, 不清会卡住旧下层的卸载
internal class DllLoadContext(string name, Dictionary<string, Assembly?> snapshot)
    : AssemblyLoadContext(name, true)
{
    private Dictionary<string, Assembly?>? _snapshot = snapshot;

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // 引用表里的程序集名不会为空
        return _snapshot?.GetValueOrDefault(assemblyName.Name!);
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void DropSnapshot()
    {
        _snapshot = null;
    }
}
