using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aix.Hosting.Loading;

// 在 aix 框架内，程序集的 LoadingContext 分为3层:
// 底层: Default ALC, 装载的是随 aix 程序启动时被加载的程序集
//      这部分程序集被 .NET 运行时持有，没法释放，一次也没法热更
//      最典型的就是 Aix.Cli, Aix.Hosting, Aix.Core, Aix.Config, Aix.Logging 等框架核心层
// 中间层: Lib Assembly Load Context, 装载的是通用库
//        如基于 Aix 的组件、独立的 C# 库(比如算法库、寻路库等)
//        最典型的有: Database, Network 等
//        这部分由 manifest.toml 的 [apps] 章节配置
//        在系统启动时由 LibAssemblies 装载
//        这个部分默认是不给热更的，但留了开放热更的口子
// 应用层: App Assembly Load Context, 装载的是应用层的库
//        如 game.dll, login.dll  等
//        这部分由 manifest.toml 的 [apps] 章节配置
//        在系统启动时由 AppAssemblies 装载
//        这部分是热更的重点
// 在系统启动过程中，底层的程序集，我们无法编排
// 但中间层和应用层的程序集，我们则需要进行分组规划，以便能使用合适的 ALC 来装载程序集
// 分组算法逻辑概括如下：
// 1. DependencyGroups 会读传入的每一个程序集(dll)的引用表，获取其依赖
// 2. 在创建分组时只会为出现在组内的程序集进行分组，以 Build(["game.dll", "common.dll"]) 举例:
//
// 依赖分组: 只读每个 dll 的元数据引用表, 把互相依赖的并成一组(一组将来共一个 ALC)
internal static class DependencyGroups
{
    // 读每个文件的引用表 -> 名单内重名报错 -> 把互相依赖的并成一组
    public static List<List<Item>> Build(IReadOnlyList<string> files)
    {
        var items = new Item[files.Count];
        var refs = new string[files.Count][];
        for (var i = 0; i < files.Count; i++)
        {
            var (name, list) = Read(files[i]);
            items[i] = new Item(name, files[i]);
            refs[i] = list;
        }

        return Group(items, refs, BuildIndex(items));
    }

    // 只读元数据, 不装载: 文件自名 + 引用表
    private static (string Name, string[] Refs) Read(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            var md = pe.GetMetadataReader();
            var name = md.GetString(md.GetAssemblyDefinition().Name);
            var list = md.AssemblyReferences
                .Select(h => md.GetString(md.GetAssemblyReference(h).Name))
                .ToArray();
            return (name, list);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to read assembly metadata: {file}", e);
        }
    }

    // 名字 -> 序号; 部署纪律是简单名全局唯一, 清单里重名直接报
    private static Dictionary<string, int> BuildIndex(Item[] items)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Length; i++)
        {
            if (index.TryGetValue(items[i].Name, out var dup))
                throw new Exception(
                    $"duplicate assembly name '{items[i].Name}': {items[i].File} and {items[dup].File}");
            index[items[i].Name] = i;
        }

        return index;
    }

    // 名单内的引用算边, 把互相依赖的并成一组
    private static List<List<Item>> Group(Item[] items, string[][] refs, Dictionary<string, int> index)
    {
        var parent = new int[items.Length];
        for (var i = 0; i < items.Length; i++) parent[i] = i;
        for (var i = 0; i < items.Length; i++)
            foreach (var r in refs[i])
                if (index.TryGetValue(r, out var j))
                    parent[Find(parent, i)] = Find(parent, j);

        var groups = new Dictionary<int, List<Item>>();
        for (var i = 0; i < items.Length; i++)
        {
            var root = Find(parent, i);
            // 字典的取值下标在键不存在时会抛, 得先试后写
            if (!groups.TryGetValue(root, out var list))
            {
                list = [];
                groups[root] = list;
            }

            list.Add(items[i]);
        }

        return [.. groups.Values];
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    // 一个待装载的程序集: 自名 + 文件路径
    public sealed class Item(string name, string file)
    {
        public string Name { get; } = name;
        public string File { get; } = file;
    }
}
