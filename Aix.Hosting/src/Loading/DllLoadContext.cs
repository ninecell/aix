using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Loading;

// 每个 dll 一个 ALC
// name: 程序集名(取自 dll 元数据, 非文件名), 解析依赖只查创建时冻结的名册快照, 查不到交默认 ALC
// 快照纪律: 旧世界的 ALC 永远解析到旧实例, 名册翻新不影响已创建的 ALC;
// 退役时必须 DropSnapshot——快照本身钉着下层程序集, 不清会卡住旧下层的卸载
internal class DllLoadContext(string name, Dictionary<string, Assembly?> snapshot)
    : AssemblyLoadContext(name, true)
{
    // 冻结的名册(整本名册的拷贝, 不止自己一条):
    // 本 ALC 里的代码首次用到某个类型时, 运行时拿被引用者的名字来问这张表;
    // 装载时不知道会引用谁, 所以全量备
    // key = 被引用的程序集简单名(不分大小写)
    // value = 本 ALC 创建那一刻名册里的现役实例(问到谁就答谁, 旧世界永远答旧)
    private Dictionary<string, Assembly?>? _snapshot = snapshot;

    // 从本 ALC 中查找程序集。查不到时, 返回 null 交默认 ALC
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        return _snapshot?.GetValueOrDefault(assemblyName.Name!);
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void DropSnapshot()
    {
        _snapshot = null;
    }
}
