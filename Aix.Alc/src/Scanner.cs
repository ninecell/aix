using System.Reflection.PortableExecutable;

namespace Aix.Alc;

internal static class Scanner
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
    public static Dictionary<string, Metadata> Scan(params string[] dirs)
    {
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            found.UnionWith(Directory.GetFiles(dir, "*.dll", ScanOptions));

        return LoadAssemblyMetadata(found);
    }

    private static Dictionary<string, Metadata> LoadAssemblyMetadata(IEnumerable<string> files)
    {
        var assemblyMetas = new Dictionary<string, Metadata>();
        var corrupt = new HashSet<string>();
        foreach (var file in files)
            try
            {
                using var fs = File.OpenRead(file);
                using var pe = new PEReader(fs);

                if (!pe.HasMetadata) continue;
                var meta = Metadata.Read(pe, Path.GetFullPath(file));
                Registry.AddMeta(meta);
            }
            catch (BadImageFormatException)
            {
                corrupt.Add(file);
            }

        return corrupt.Count > 0
            ? throw new Exception($"bad dll files: {string.Join(";", corrupt)}")
            : assemblyMetas;
    }
}
