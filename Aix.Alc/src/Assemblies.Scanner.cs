using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 递归扫描指定目录中的程序集文件，创建 Assemblies 实例。
    // 说明：跳过原生库和卫星资源程序集。扫描出错时一次列出所有问题，不返回部分结果。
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

    // 列出各个目录下的程序集文件，按绝对路径去重。
    // 说明：同一目录下先列浅层文件，再按路径排序，保证报错顺序稳定。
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

    // 读取托管程序集的元数据，收集损坏或无法读取的文件信息。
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

    // 检查程序集是否重复部署，或与默认环境提供的程序集重名。
    private static void CheckConflicts(List<Metadata> entries, List<string> problems)
    {
        foreach (var group in entries.GroupBy(m => m.Identity.Name, NameComparer))
            if (Defaults.FrameworkFile(group.Key) is { } provided)
            {
                // 默认环境的文件本身可以被扫描，但不能在别处再部署同名文件。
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

    // 生成与默认程序集重名的错误信息，列出两个文件的路径和版本。
    private static string Provided(Metadata copy, string provided)
    {
        return $"'{copy.Dll}' ({copy.Identity.Name} {copy.Identity.Version}): " +
               $"this assembly is provided by aix or .NET itself " +
               $"('{provided}', {AssemblyName.GetAssemblyName(provided).Version}) and must not be deployed again";
    }
}
