using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Loading;

internal class AppLoadContext(IReadOnlyList<string> group)
    : AssemblyLoadContext(string.Join(";", group), true)
{
    // 组内程序集名(不带 .dll)
    private readonly HashSet<string> _group = new(group, StringComparer.OrdinalIgnoreCase);

    protected override Assembly? Load(AssemblyName name)
    {
        // 运行时拿来解析的名字都带名字(引用表里的程序集名)
        var n = name.Name!;

        // 本组内的:装载时已逐个显式装进本 ALC,这里从已装集合里找
        // 找不到说明清单漏了它; 这个错经运行时转手, 到调用方手上长成 FileLoadException(装载失败)
        if (!_group.Contains(n)) return null;
        var loaded = Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, n, StringComparison.OrdinalIgnoreCase));
        return loaded ??
               throw new Exception(
                   $"assembly '{n}' is in the module group but was not loaded, check manifest assemblies");

        // 组外:返回 null, 运行时会去默认 ALC 解析(框架与第三方包都在那边)
    }
}
