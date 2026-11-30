using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

// metadata scanner

public sealed partial record Metadata
{
    private static MetadataLoadContext _loader = null!;

    // 扫描给定文件夹下的所有 dll (去重)，为每个程序集建立基本的 Meta 信息, 登记进名册。
    // 逐个文件处理: 读不出的文件、同名不同内容的几份都只跳过它们自己, 其余照常登记;
    // 跳过的原因以文字返回, 由调用方决定是报错退出还是只打一行
    public static IReadOnlyList<Metadata> Scan(string[] dirs, bool? recurse = true)
    {
        // 排除卫星资源件: 标准名 <主名>.<culture>.resources.dll, 尾巴统一是 .resources.dll(注意 resources 有 s)
        var files = Files(dirs, recurse != false)
            .Where(f => !CultureResource.IsResource(f))
            .ToArray();
        var pool = files.Union(Defaults.FrameworkAssemblies());
        _loader = new MetadataLoadContext(new PathAssemblyResolver(pool));
        return Register(ReadAll(files));
    }

    // 列文件: 某个目录读不了(不存在/没权限)只记一条, 别的目录照扫。
    // 相对路径先补成全路径: 列出来的文件跟着是全路径, 读元数据只收全路径
    private static HashSet<string> Files(string[] dirs, bool recurse)
    {
        var problems = new List<string>();
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            try
            {
                found.UnionWith(Dirs.AssemblyFiles(Path.GetFullPath(dir), recurse));
            }
            catch (Exception e)
            {
                problems.Add($"cannot scan directory '{dir}': {e.Message}");
            }

        return problems.Count > 0 ? throw new Exception($"{string.Join("\n", problems)}") : found;
    }


    // 按名字分组登记, 同名同内容的几份只登记一份:
    // 名册里已有同名的(先前扫过的目录), 名册那份保留, 内容和它不同的几份报出来、不登记;
    // 名册里没有的, 同名不同内容的整组都不登记——留哪份都是猜
    private static List<Metadata> Register(List<Metadata> metas)
    {
        var problems = new List<string>();
        // 将所有 metadata 按名字分组，用于检查是否存在同名的程序集
        var groups = metas.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            if (GetMeta(group.Key) is { } kept)
            {
                var differ = string.Join(", ", group.Where(m => m != kept).Select(m => m.Dll));
                if (differ.Length > 0)
                    problems.Add($"found ambiguous assembly: {group.Key}, in files: {differ}, " +
                                 $"differs from the registered '{kept.Dll}' (kept the registered one)");
                continue;
            }

            if (group.Distinct().Count() > 1)
            {
                var files = string.Join(", ", group.Select(m => m.Dll));
                problems.Add($"found ambiguous assembly: {group.Key}, in files: {files} (none registered)");
                continue;
            }

            try
            {
                AddMeta(group.First());
            }
            catch (Exception e)
            {
                problems.Add($"{e.Message} (not registered)");
            }
        }

        return problems.Count > 0 ? throw new Exception($"{string.Join("\n", problems)}") : metas;
    }
}
