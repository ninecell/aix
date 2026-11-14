using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Hosting.Loading;

// 依赖表: 读名单里每个 dll 的元数据引用表, 重名报错, 拓扑排序(被依赖的在前)
// 每个 dll 一个 ALC 的装载顺序、热更的上行闭包, 都以这张表为准
internal static class DependencyTable
{
    // 读名单 -> 重名检查 -> 拓扑排序
    public static Table Build(IReadOnlyList<string> files)
    {
        var items = new Item[files.Count];
        var refs = new string[files.Count][];
        for (var i = 0; i < files.Count; i++)
        {
            var (name, list) = Read(files[i]);
            items[i] = new Item(name, files[i]);
            refs[i] = list;
        }

        var refsByName = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Length; i++)
            refsByName[items[i].Name] = refs[i];

        return new Table(Order(items, refs, BuildIndex(items)), refsByName);
    }

    // 只读一个文件的元数据(自名 + 全部引用), 热更装载/对账用
    public static (string Name, string[] Refs) Read(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            using var pe = new PEReader(fs);
            var meta = pe.GetMetadataReader();

            // 自名以程序集内部元数据为准, 不看文件名(文件改名装载照常)
            var def = meta.GetAssemblyDefinition();
            var name = meta.GetString(def.Name)!;

            var list = new List<string>();
            foreach (var handle in meta.AssemblyReferences)
            {
                var r = meta.GetAssemblyReference(handle);
                list.Add(meta.GetString(r.Name)!);
            }

            return (name, [.. list]);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to read assembly metadata '{file}'", e);
        }
    }

    // 名字 -> 序号; 部署纪律是简单名全局唯一, 清单里重名直接报
    private static Dictionary<string, int> BuildIndex(Item[] items)
    {
        var index = new Dictionary<string, int>(items.Length, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Length; i++)
            if (!index.TryAdd(items[i].Name, i))
                throw new Exception($"duplicate assembly name '{items[i].Name}'");
        return index;
    }

    // Kahn 拓扑排序, 边只算名单内的引用(引用名单外的算环境件, 不参与排序)
    // 排不完 = 名单内有环; C# 工具链正常产不出互相引用的程序集(编译期元数据依赖
    // 天然无环), 这里报出来防的是异常产物
    private static List<Item> Order(Item[] items, string[][] refs, Dictionary<string, int> index)
    {
        var dependents = new List<int>[items.Length]; // i 的名单内依赖 -> 依赖 i 的序号们
        var degree = new int[items.Length]; // 名单内依赖计数
        for (var i = 0; i < items.Length; i++) dependents[i] = [];
        for (var i = 0; i < items.Length; i++)
            foreach (var r in refs[i])
                if (index.TryGetValue(r, out var j))
                {
                    dependents[j].Add(i);
                    degree[i]++;
                }

        var queue = new Queue<int>(Enumerable.Range(0, items.Length).Where(i => degree[i] == 0));
        var ordered = new List<Item>(items.Length);
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            ordered.Add(items[i]);
            foreach (var d in dependents[i])
                if (--degree[d] == 0)
                    queue.Enqueue(d);
        }

        if (ordered.Count < items.Length)
            throw new Exception("circular dependency among: "
                                + string.Join(", ", items.Where((_, i) => degree[i] > 0).Select(x => x.Name)));
        return ordered;
    }

    // 一个待装载的程序集: 自名 + 文件路径
    public sealed record Item(string Name, string File);
}

// 一份装载名单的产物: 拓扑序清单 + 每个成员的引用表(元数据原样, 含名单外的)
internal sealed class Table(List<DependencyTable.Item> ordered, IReadOnlyDictionary<string, string[]> refs)
{
    public List<DependencyTable.Item> Ordered { get; } = ordered;

    // name -> 它引用的全部程序集名(元数据原样, 不过滤)
    public IReadOnlyDictionary<string, string[]> Refs { get; } = refs;
}
