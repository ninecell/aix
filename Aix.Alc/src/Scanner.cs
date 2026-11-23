using System.Reflection.PortableExecutable;

namespace Aix.Alc;

internal class Scanner
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions ScanOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };


    // 递归扫描给定文件夹下的所有 dll (去重)，为每个程序集建立基本的 Meta 信息
    // 初始化本进程启动环境下的 Assembly Registry 数据
    // 一般只会调用一次(但这里目前没做限制)
    public static Dictionary<string, Meta> Scan(params string[] dirs)
    {
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            found.UnionWith(Directory.GetFiles(dir, "*.dll", ScanOptions));

        return LoadAssemblyMetadata(found);
    }

    // 三档分类, 只读 PE 头(不加载、不进任何 ALC, 与 Meta.Read 同款姿势):
    //   构造 PEReader 就抛 = 连合法 PE 都不是(拷一半/空文件/文本改名) -> 损坏
    //   HasMetadata = false: PE 头没有 CLR 元数据目录(C++ 原生库、NativeAOT 产物) -> 非托管
    //   元数据读不出(BadImageFormatException) = 头还在但元数据坏了 -> 损坏
    private static Dictionary<string, Meta> LoadAssemblyMetadata(IEnumerable<string> files)
    {
        var assemblyMetas = new Dictionary<string, Meta>();
        var corrupt = new HashSet<string>();
        foreach (var file in files)
        {
            // 卫星资源程序集(culture 子目录里的 *.resources.dll)跳过: 同名不同 Mvid 是常态
            // (各语言内容不同), 又不是装载单位, 不进名册。代价: 不在名册就不经 Load 路由,
            // 本地化资源只能指望默认 ALC 自己的目录探测去找, 摆在子目录里的捆取不到
            if (file.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var fs = File.OpenRead(file);
                using var pe = new PEReader(fs);

                if (!pe.HasMetadata) continue;

                var meta = Meta.Read(pe, Path.GetFullPath(file));
                assemblyMetas.TryGetValue(meta.Name, out var old);
                if (old == null)
                {
                    assemblyMetas.Add(meta.Name, meta);
                    continue;
                }

                if (old != meta)
                    throw new Exception($"found ambiguous assembly: {meta.Name}, in files: {file},{old.File}");
            }
            catch (BadImageFormatException)
            {
                corrupt.Add(file);
            }
        }

        return corrupt.Count > 0
            ? throw new Exception($"bad dll files: {string.Join(";", corrupt)}")
            : assemblyMetas;
    }
}
