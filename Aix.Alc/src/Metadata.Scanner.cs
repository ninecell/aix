using Aix.Utils;

namespace Aix.Alc;

// metadata scanner

public sealed partial record Metadata
{
    // 扫描只在启动时做一次(热更走 Assemblies.Load, 不重新扫描): 第二次调用直接报错, Assemblies.Clear(测试用)时复位
    private static bool _scanned;

    // 扫描给定文件夹下的所有 dll (去重)，为每个程序集建立基本的 Meta 信息, 登记进名册。
    // 逐个文件处理: 读不出的文件、同名不同内容的几份都只跳过它们自己, 其余照常登记;
    // 跳过的原因以文字返回, 由调用方决定是报错退出还是只打一行。
    // 返回进了名册的那些(每个程序集一份, 登记哪份见 Register), 和不影响启动的提示(被压住的副本内容不同时)
    public static ScanResult Scan(string[] dirs)
    {
        lock (Gate)
        {
            if (_scanned)
                throw new InvalidOperationException(
                    "assemblies have already been scanned, scanning runs once at startup");
            _scanned = true;
        }

        var problems = new List<string>();
        var metas = new List<Metadata>();
        foreach (var file in AssemblyFiles(dirs, true))
            try
            {
                metas.Add(Read(file, false));
            }
            // 全量扫描时忽略没有元数据的 dll: 这些程序集可能是 native 的
            catch (NoMetadataException)
            {
            }
            // 卫星资源件(读取时按元数据语种识别)不进名册: aix 运行在全球化固定模式下, 不使用按语种区分的资源
            catch (SatelliteAssemblyException)
            {
            }
            // 坏掉/不完整 的程序集文件
            catch (BadImageFormatException e)
            {
                problems.Add($"{e.Message} (bad dll format)");
            }
            catch (Exception e)
            {
                problems.Add($"cannot read assembly '{file}': {(e.InnerException ?? e).Message}");
            }

        return problems.Count > 0
            ? throw new Exception($"{string.Join("\n", problems)}")
            : Register(metas);
    }

    // 列文件: 某个目录读不了(不存在/没权限)只记一条, 别的目录照扫。
    // 相对路径先补成全路径: 列出来的文件跟着是全路径, 读元数据只收全路径。
    // 先后是定的(目录枚举本身不保证顺序): 按给定目录的先后, 每个目录里先浅后深、同层按路径序;
    // 同一个文件从两个目录都列到时只留一次
    private static List<string> AssemblyFiles(string[] dirs, bool recurse)
    {
        var problems = new List<string>();
        var found = new List<string>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var dir in dirs)
            try
            {
                var files = Dirs.AssemblyFiles(Path.GetFullPath(dir), recurse)
                    .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar))
                    .ThenBy(f => f, StringComparer.Ordinal);
                foreach (var file in files)
                    if (seen.Add(file))
                        found.Add(file);
            }
            catch (Exception e)
            {
                problems.Add($"cannot scan directory '{dir}': {e.Message}");
            }

        return problems.Count > 0 ? throw new Exception($"{string.Join("\n", problems)}") : found;
    }


    // 按名字分组登记, 每个程序集名登记一份(只扫一次: 开扫时名册里没有扫出来的东西):
    // 名字在 TPA 清单里的归 Default(见 Framework), 其余按 Pick 挑一份(见 Choose)
    private static ScanResult Register(List<Metadata> metas)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        // 每个程序集名在名册里登记的那份
        var registered = new List<Metadata>();
        // 将所有 metadata 按名字分组，用于检查是否存在同名的程序集
        var groups = metas.GroupBy(m => m.Name.Name!, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var copies = group.ToList();
            var chosen = Defaults.IsFrameworkName(group.Key)
                ? Framework(copies, warnings)
                : Choose(copies, warnings, problems);
            if (chosen is null) continue;

            try
            {
                registered.Add(AddMeta(chosen));
            }
            catch (Exception e)
            {
                problems.Add($"{e.Message} (not registered)");
            }
        }

        return problems.Count > 0
            ? throw new Exception($"{string.Join("\n", problems)}")
            : new ScanResult(registered, warnings);
    }

    // 名字在 TPA 清单里的一组: 运行时按名字解析一律交给 Default, 扫到的副本都轮不到, 不算歧义。
    // 扫到的正是 TPA 那个文件就返回它去登记(命令发现要读它); 别的副本记成被压住的(显式装载时照样交给 Default),
    // 内容和 TPA 那份不同的提示一句
    private static Metadata? Framework(List<Metadata> copies, List<string> warnings)
    {
        var own = copies.FirstOrDefault(m => Defaults.Taken(m.Dll));
        var shadowed = copies.Where(m => !ReferenceEquals(m, own)).ToList();
        if (shadowed.Count == 0) return own;

        // 拿来比内容的 TPA 那份: 扫到了就用它, 没扫到(在框架目录里)就现读; 名字在 TPA 清单里, 文件一定在
        var runtime = own ?? Read(Defaults.FrameworkFile(copies[0].Name.Name!)!, false);
        foreach (var copy in shadowed)
        {
            AddShadow(copy);
            if (copy != runtime) warnings.Add(Shadowed(copy, runtime) + Newer(copy, runtime));
        }

        return own;
    }

    // 其余的一组: 按 Pick 挑一份。挑中的归默认 ALC 时, 同名的其余几份(内容不同也一样)运行时都轮不到,
    // 不算歧义, 内容不同的提示一句; 否则同名不同内容的整组都不登记——留哪份都是猜
    private static Metadata? Choose(List<Metadata> copies, List<string> warnings, List<string> problems)
    {
        var chosen = Pick(copies);
        var differ = copies.Where(m => m != chosen).ToList();
        if (differ.Count == 0) return chosen;

        if (!Defaults.Taken(chosen.Dll))
        {
            var files = string.Join(", ", copies.Select(m => m.Dll));
            problems.Add($"found ambiguous assembly: {chosen.Name.Name}, in files: {files} (none registered)");
            return null;
        }

        warnings.AddRange(differ.Select(m => Shadowed(m, chosen)));
        return chosen;
    }

    // 同名的几份里挑登记哪一份, 不靠目录枚举顺序:
    // 归默认 ALC 的那份(装载时交给 Default, 不另起一份) > 文件名就是"程序集名.dll"的 > 列文件的先后(见 Files)
    private static Metadata Pick(List<Metadata> copies)
    {
        if (copies.Count == 1) return copies[0];
        return copies
            .OrderByDescending(m => Defaults.Taken(m.Dll))
            .ThenByDescending(m => string.Equals(Path.GetFileName(m.Dll), $"{m.Name.Name}.dll",
                StringComparison.OrdinalIgnoreCase))
            .First();
    }

    // 被压住的副本的提示: 带两边的路径和版本
    private static string Shadowed(Metadata copy, Metadata used)
    {
        return $"'{copy.Dll}' ({copy.Name.Name} {copy.Name.Version}) is ignored, " +
               $"using the default copy '{used.Dll}' ({used.Name.Version})";
    }

    // 名字在 TPA 清单里的副本比 TPA 那份新时点明: 这类名字运行时按名字解析会核版本, 按新版编译的代码装不上
    private static string Newer(Metadata copy, Metadata runtime)
    {
        return copy.Name.Version > runtime.Name.Version
            ? $"; it is newer, so code compiled against {copy.Name.Version} will fail to load"
            : "";
    }
}

// 扫描结果: 进了名册的那些(每个程序集一份) + 不影响启动的提示(被压住的副本内容不同), 提示怎么打由调用方定
public sealed record ScanResult(IReadOnlyList<Metadata> Metas, IReadOnlyList<string> Warnings);
