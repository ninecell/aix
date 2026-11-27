namespace Aix.Alc;

internal static class Scanner
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions Recurse = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 只看顶层(aix 自身所在目录用):部署根就是 exe 目录时,往下递归会把 libs/apps 里的业务 dll 也算成 aix 自己的
    private static readonly EnumerationOptions NoRecurse = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };


    // 扫描给定文件夹下的所有 dll (去重)，为每个程序集建立基本的 Meta 信息, 登记进名册。
    // 逐个文件处理: 读不出的文件、同名不同内容的几份都只跳过它们自己, 其余照常登记;
    // 跳过的原因以文字返回, 由调用方决定是报错退出还是只打一行
    public static List<string> Scan(string[] dirs, bool? recurse = true)
    {
        var problems = new List<string>();
        var metas = Read(Files(dirs, recurse != false, problems), problems);
        Register(metas, problems);
        return problems;
    }

    // 列文件: 某个目录读不了(不存在/没权限)只记一条, 别的目录照扫。
    // 相对路径先补成全路径: 列出来的文件跟着是全路径, 读元数据只收全路径
    private static HashSet<string> Files(string[] dirs, bool recurse, List<string> problems)
    {
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            try
            {
                found.UnionWith(Directory.GetFiles(Path.GetFullPath(dir), "*.dll", recurse ? Recurse : NoRecurse));
            }
            catch (Exception e)
            {
                problems.Add($"cannot scan directory '{dir}': {e.Message}");
            }

        return found;
    }

    // 读元数据: 原生 dll(没有元数据)不算问题, 直接略过; 读不出的(坏文件/读不了)只跳过它自己
    private static List<Metadata> Read(IEnumerable<string> files, List<string> problems)
    {
        var metas = new List<Metadata>();
        foreach (var file in files)
            try
            {
                // 卫星件跟着主程序集的声明定位, 不把每个语种当成同名业务库登记
                if (Metadata.Read(file, false) is { Culture.Length: 0 } meta) metas.Add(meta);
            }
            catch (Exception e)
            {
                problems.Add($"cannot read assembly '{file}' (skipped): {(e.InnerException ?? e).Message}");
            }

        return metas;
    }

    // 按名字分组登记, 同名同内容的几份只登记一份:
    // 名册里已有同名的(先前扫过的目录), 名册那份保留, 内容和它不同的几份报出来、不登记;
    // 名册里没有的, 同名不同内容的整组都不登记——留哪份都是猜
    private static void Register(List<Metadata> metas, List<string> problems)
    {
        foreach (var group in metas.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (Registry.GetMeta(group.Key) is { } kept)
            {
                var differ = string.Join(", ", group.Where(m => m != kept).Select(m => m.File));
                if (differ.Length > 0)
                    problems.Add($"found ambiguous assembly: {group.Key}, in files: {differ}, " +
                                 $"differs from the registered '{kept.File}' (kept the registered one)");
                continue;
            }

            if (group.Distinct().Count() > 1)
            {
                var files = string.Join(", ", group.Select(m => m.File));
                problems.Add($"found ambiguous assembly: {group.Key}, in files: {files} (none registered)");
                continue;
            }

            try
            {
                var meta = group.First();
                if (!Defaults.Taken(meta.Name)) DefaultResources.Check(meta);
                Registry.AddMeta(meta);
            }
            catch (Exception e)
            {
                problems.Add($"{e.Message} (not registered)");
            }
        }
    }
}
