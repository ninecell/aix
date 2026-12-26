using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 每次扫描都返回独立的集合。部署有问题时一次列出所有错误，不返回不完整的结果。
    public static Assemblies Scan(string[] dirs)
    {
        var problems = new List<string>();
        var files = FindFiles(dirs, problems);
        var entries = ReadAssemblies(files, problems);
        CheckConflicts(entries, problems);
        return problems.Count > 0
            ? throw new AssemblyScanException(problems)
            : new Assemblies(entries);
    }

    // 目录可能重叠，同一文件只读一次。按目录顺序先浅后深地列出文件，让报错顺序保持稳定。
    private static List<string> FindFiles(string[] dirs, List<string> problems)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(PathsComparer);
        foreach (var dir in dirs)
            try
            {
                var paths = Dirs.AssemblyFiles(Path.GetFullPath(dir), true)
                    .OrderBy(path => path.Count(c => c == Path.DirectorySeparatorChar))
                    .ThenBy(path => path, StringComparer.Ordinal);
                files.AddRange(paths.Where(seen.Add));
            }
            catch (Exception e)
            {
                problems.Add($"cannot scan directory '{dir}': {e.Message}");
            }

        return files;
    }

    // 部署目录里允许有原生库和卫星资源程序集，两者都不登记。损坏或读不出的文件必须报错。
    private static List<Metadata> ReadAssemblies(List<string> files, List<string> problems)
    {
        var entries = new List<Metadata>();
        foreach (var file in files)
            try
            {
                entries.Add(Metadata.Read(file));
            }
            catch (Exception e) when (e is NoMetadataException or SatelliteAssemblyException)
            {
                continue;
            }
            catch (BadImageFormatException e)
            {
                problems.Add($"{e.Message} (bad dll format)");
            }
            catch (Exception e)
            {
                problems.Add($"cannot read assembly '{file}': {(e.InnerException ?? e).Message}");
            }

        return entries;
    }

    // 同一个程序集只能部署一份。即使文件名不同或内容完全相同，也要列出所有冲突路径。
    private static void CheckConflicts(List<Metadata> entries, List<string> problems)
    {
        foreach (var group in entries.GroupBy(m => m.Identity.Name, NameComparer))
            if (Defaults.FrameworkFile(group.Key) is { } provided)
            {
                // 可以扫描默认环境使用的文件本身，不能在别处再部署一份。
                problems.AddRange(from copy in @group
                    where !PathsComparer.Equals(copy.Dll, provided)
                    select Provided(copy, provided));
            }
            else if (group.Count() > 1)
            {
                var paths = string.Join(", ", group.Select(m => $"'{m.Dll}'"));
                problems.Add($"assembly '{group.Key}' is deployed more than once: {paths}");
            }
    }

    // 同时列出两个版本，便于判断业务编译时引用的版本是否与运行环境一致。
    private static string Provided(Metadata copy, string provided)
    {
        return $"'{copy.Dll}' ({copy.Identity.Name} {copy.Identity.Version}): " +
               $"this assembly is provided by aix or .NET itself " +
               $"('{provided}', {AssemblyName.GetAssemblyName(provided).Version}) and must not be deployed again";
    }
}
