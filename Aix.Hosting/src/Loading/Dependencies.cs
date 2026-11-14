using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Hosting.Loading;

// 依赖数据: 名单里每个 dll 的"叫什么名 + 引用了谁", 加上拓扑序(被依赖的在前)
// 每个 dll 一个 ALC 的装载顺序、热更的上行闭包, 都以这份数据为准
// (旧 DependencyGroups 的无向并查集已废: 换版单位不再按"组", 按上行闭包, 见 Registry.Upgrade)
internal static class Dependencies
{
    // 分析每一个 dll 文件的依赖, 重名报错, 返回拓扑序清单(被依赖的在前)
    internal static List<AssemblyInfo> Build(IReadOnlyList<string> files)
    {
        // 先整个清单读完再查重: 坏文件的报错不被重名挡道
        var infos = files.Select(Read).ToList();

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos.Where(info => !names.Add(info.Name)))
            throw new Exception($"duplicate assembly name '{info.Name}'");

        return Sort(infos);
    }

    // 只读一个文件的元数据(自名 + 全部引用), 热更换版读新文件用
    internal static AssemblyInfo Read(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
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

            return new AssemblyInfo(name, file, refs);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to read assembly metadata '{file}'", e);
        }
    }

    // 拓扑排序(被依赖的在前): 一轮轮挑"名单内依赖都已就位"的成员, 挑不动 = 有环
    // 名单外的引用算环境件(默认 ALC/TPA 那侧), 不参与排序。
    // C# 工具链正常产不出互相引用的程序集(编译期元数据依赖天然无环), 报环防的是异常产物。
    // 每轮全量扫一遍(O(n^2)): 名单就几十个 dll 且只在装载时跑一次, 不值得上队列那套
    private static List<AssemblyInfo> Sort(List<AssemblyInfo> infoList)
    {
        var noCase = StringComparer.OrdinalIgnoreCase;
        var inList = infoList.Select(i => i.Name).ToHashSet(noCase);

        var placed = new HashSet<string>(noCase);
        var ordered = new List<AssemblyInfo>(infoList.Count);
        while (ordered.Count < infoList.Count)
        {
            // 就绪 = 自己没就位过, 且名单内引用全都就位了(名单外的不管)
            var ready = infoList
                .Where(i => !placed.Contains(i.Name)
                            && i.Refs.All(r => !inList.Contains(r) || placed.Contains(r)))
                .ToList();
            if (ready.Count == 0)
                throw new Exception($"circular dependency among: {string.Join(", ",
                    infoList.Where(i => !placed.Contains(i.Name)).Select(i => i.Name))}");

            foreach (var info in ready)
            {
                ordered.Add(info);
                placed.Add(info.Name);
            }
        }

        return ordered;
    }
}
