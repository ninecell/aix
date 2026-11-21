using System.Reflection.PortableExecutable;

namespace Aix.Alc;

// assembly(dll) scanner

public static partial class Registry
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions ScanOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // Managed 托管 dll(C# dll), 装载与命令发现只对这份做
    private static readonly Dictionary<string, Meta> AssemblyMetas = [];

    // Unmanaged 合法 PE 但没有 CLR 元数据(C++ 原生库、NativeAOT 产物等)
    private static readonly HashSet<string> Unmanaged = [];

    // 获取本 Registry 中所有程序集的文件路径
    public static IReadOnlySet<string> Files => AssemblyMetas.Values.Select(m => m.File).ToHashSet();

    // 递归扫描给定文件夹下的所有 dll (去重)，为每个程序集建立基本的 Meta 信息
    // 初始化本进程启动环境下的 Assembly Registry 数据
    // 一般只会调用一次(但这里目前没做限制)
    public static void Setup(params string[] dirs)
    {
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            found.UnionWith(Directory.GetFiles(dir, "*.dll", ScanOptions));

        Classify(found);
    }

    private static Meta GetMetaByFile(string file)
    {
        file = Path.GetFullPath(file);

        var cached = AssemblyMetas.Values.FirstOrDefault(m => m.File == file);
        if (cached is not null) return cached;

        var meta = Meta.Read(file);
        AssemblyMetas.Add(meta.Name, meta);
        return meta;
    }

    // 三档分类, 只读 PE 头(不加载、不进任何 ALC, 与 Meta.Read 同款姿势):
    //   构造 PEReader 就抛 = 连合法 PE 都不是(拷一半/空文件/文本改名) -> 损坏
    //   HasMetadata = false: PE 头没有 CLR 元数据目录(C++ 原生库、NativeAOT 产物) -> 非托管
    //   元数据读不出(BadImageFormatException) = 头还在但元数据坏了 -> 损坏
    private static void Classify(IEnumerable<string> files)
    {
        var corrupt = new HashSet<string>();
        foreach (var file in files)
            try
            {
                using var fs = File.OpenRead(file);
                using var pe = new PEReader(fs);

                if (!pe.HasMetadata)
                {
                    Unmanaged.Add(file);
                    continue;
                }

                var meta = Meta.Read(pe, Path.GetFullPath(file));
                // TODO: 如果已经存在了怎么办?
                AssemblyMetas.TryAdd(meta.Name, meta);
            }
            catch (BadImageFormatException)
            {
                corrupt.Add(file);
            }

        if (corrupt.Count > 0) throw new Exception($"bad dll files: {string.Join(";", corrupt)}");
    }
}
