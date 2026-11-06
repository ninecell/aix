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
        if (_group.Contains(n))
        {
            var loaded = Assemblies.FirstOrDefault(a =>
                string.Equals(a.GetName().Name, n, StringComparison.OrdinalIgnoreCase));
            return loaded ??
                   throw new Exception(
                       $"assembly '{n}' is in the module group but was not loaded, check manifest assemblies");
        }

        // 组外先看 libs:libs 装载时登记的那份实例,直接返回,不装第二份
        if (LibAssemblies.TryGet(n, out var lib)) return lib;

        // 组外又不在 libs:返回 null, 运行时会去默认 ALC 解析(框架与第三方包都在那边)
        return null;
    }

    // 组内逐个显式装载,名字比对防"读元数据和装载之间文件被换";libs 组和 apps 组共用
    internal List<Assembly> LoadItems(List<DependencyGroups.Item> members)
    {
        var loaded = new List<Assembly>(members.Count);
        foreach (var item in members)
        {
            Assembly asm;
            try
            {
                asm = LoadFromAssemblyPath(item.File);
            }
            catch (Exception e)
            {
                throw new Exception($"failed to load '{item.File}' from manifest", e);
            }

            // 装出来的名字和元数据对不上 = 读元数据和装载之间文件被换了
            if (!string.Equals(asm.GetName().Name, item.Name, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"file '{item.File}' no longer contains assembly '{item.Name}'");
            loaded.Add(asm);
        }

        return loaded;
    }
}
