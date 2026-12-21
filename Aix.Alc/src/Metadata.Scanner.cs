using System.Reflection;
using Aix.Logging;
using Aix.Utils;
using Microsoft.Extensions.Logging;

namespace Aix.Alc;

// metadata scanner

public sealed partial record Metadata
{
    // 扫描只在启动时做一次(热更走 Assemblies.Load, 不重新扫描): 第二次调用直接报错, Assemblies.Clear(测试用)时复位
    private static bool _scanned;
    private static readonly ILogger Logger = Logging.LoggerFactory.Create<Metadata>();

    // 扫描给定文件夹下的所有 dll，为每个程序集建立基本的 metadata 信息, 登记进名册, 返回登记的那些(每个程序集一份)。
    // 一个程序集只能部署一份: 读不出的文件、同一个程序集出现在多个文件里(内容相同也算)、
    // 名字属于 aix 自己或 .NET 自带的程序集却另带了一份, 都是部署错误, 汇总起来一次报出, 一份都不登记
    public static IReadOnlyList<Metadata> Scan(string[] dirs)
    {
        lock (Gate)
        {
            if (_scanned)
                throw new InvalidOperationException(
                    "assemblies have already been scanned, scanning runs once at startup");
            _scanned = true;
        }

        // Debug 而不是 Info: 扫描早于 Logger.Config, 这行只能走出厂默认控制台(Info 及以上、写标准输出),
        // 而这个阶段的标准输出是 aix 命令的输出, 按 Info 会混进去(aix version 的输出就不止版本号了)
        Logger.Debug("Scanning assemblies from dirs {dirs}", [dirs]);

        var problems = new List<string>();
        var metas = new List<Metadata>();
        foreach (var file in AssemblyFiles(dirs, true, problems))
            try
            {
                var meta = Read(file, false);
                Logger.Debug("create metadata for assembly: {name}", meta.Name.Name);
                metas.Add(meta);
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

        return Register(metas, problems);
    }

    // 列文件: 某个目录读不了(不存在/没权限)记一条进 problems, 别的目录照扫。
    // 相对路径先补成全路径: 列出来的文件跟着是全路径, 读元数据只收全路径。
    // 先后是定的(目录枚举本身不保证顺序): 按给定目录的先后, 每个目录里先浅后深、同层按路径序;
    // 同一个文件从两个目录都列到时只留一次
    private static List<string> AssemblyFiles(string[] dirs, bool recurse, List<string> problems)
    {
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
                found.AddRange(files.Where(seen.Add));
            }
            catch (Exception e)
            {
                problems.Add($"cannot scan directory '{dir}': {e.Message}");
            }

        return found;
    }


    // 按名字分组检查, 查出的问题和列文件、读文件时的问题一起一次报出; 有任何问题就一份都不登记, 都没问题再逐个登记
    private static IReadOnlyList<Metadata> Register(List<Metadata> metas, List<string> problems)
    {
        var unique = new List<Metadata>();
        foreach (var group in metas.GroupBy(m => m.Name.Name!, StringComparer.OrdinalIgnoreCase))
            if (Registrable(group.Key, group.ToList(), problems) is { } meta)
                unique.Add(meta);

        return problems.Count > 0
            ? throw new AssemblyScanException(problems)
            : [.. unique.Select(AddMeta)];
    }

    // 一个名字扫到的几个文件: 返回要登记的那个(没有就给 null), 查出的问题记进 problems
    private static Metadata? Registrable(string name, List<Metadata> copies, List<string> problems)
    {
        // 名字属于 aix 自己或 .NET 自带的程序集(在 TPA 清单里): 运行时按名字只会用 aix/.NET 的那个文件。
        // 扫到的正是那个文件就登记(命令发现要读它); 其余同名文件不管内容是否相同, 都是部署里多带的
        if (Defaults.FrameworkFile(name) is { } provided)
        {
            Metadata? own = null;
            foreach (var copy in copies)
                if (SamePath(copy.Dll, provided)) own = copy;
                else problems.Add(Provided(copy, provided));
            return own;
        }

        if (copies.Count == 1) return copies[0];
        problems.Add(Duplicated(name, copies.Select(m => m.Dll)));
        return null;
    }

    // 部署里另带了一份 aix/.NET 自己的程序集: 带上两边的路径和版本, 业务按更新的版本编译时一眼看得出来
    private static string Provided(Metadata copy, string provided)
    {
        return
            $"'{copy.Dll}' ({copy.Name.Name} {copy.Name.Version}): this assembly is provided by aix or .NET itself " +
            $"('{provided}', {AssemblyName.GetAssemblyName(provided).Version}) and must not be deployed again";
    }
}
