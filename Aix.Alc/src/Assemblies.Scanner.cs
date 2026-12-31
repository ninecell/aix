using System.Reflection;
using Aix.Utils;

namespace Aix.Alc;

public sealed partial class Assemblies
{
    // 递归扫描指定目录，返回找到的托管程序集及其文件内容。
    // 说明：跳过原生库和卫星资源程序集。扫描出错时一次列出所有问题，不返回部分结果。
    public static Assemblies Scan(string[] dirs)
    {
        var problems = new List<string>();
        var files = FindFiles(dirs, problems);
        var entries = ReadAssemblies(files, problems);
        return problems.Count > 0
            ? throw new AlcException(problems)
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

    // 按程序集声明的简单名建立索引，收集重复部署和与默认环境重名的问题。
    private static Dictionary<string, AssemblyImage> ReadAssemblies(List<string> files, List<string> problems)
    {
        var entries = new Dictionary<string, AssemblyImage>(files.Count, NameComparer);
        Dictionary<string, List<string>>? duplicates = null;
        foreach (var file in files)
        {
            var image = ReadAssembly(file, problems);
            if (image is null) continue;

            var name = image.Identity.Name;
            // 默认环境的原件可以扫描，其他位置的每份副本都要单独报告。
            if (Defaults.FrameworkFile(name) is { } provided && !PathsComparer.Equals(image.Dll, provided))
            {
                problems.Add(Provided(image, provided));
                continue;
            }

            if (entries.TryAdd(name, image)) continue;

            // 同名文件合并为一条错误。只保留副本路径，不必保留它们的文件内容。
            duplicates ??= new Dictionary<string, List<string>>(NameComparer);
            if (!duplicates.TryGetValue(name, out var paths))
            {
                var first = entries[name];
                paths = [first.Dll];
                duplicates.Add(first.Identity.Name, paths);
            }

            paths.Add(image.Dll);
        }

        if (duplicates is null) return entries;
        foreach (var (name, paths) in duplicates)
        {
            var locations = string.Join(", ", paths.Select(path => $"'{path}'"));
            problems.Add($"assembly '{name}' is deployed more than once: {locations}");
        }

        return entries;
    }

    // 读取单个托管程序集。跳过原生库和卫星资源程序集，其他读取错误记入问题清单。
    private static AssemblyImage? ReadAssembly(string file, List<string> problems)
    {
        try
        {
            return AssemblyImage.Read(file);
        }
        catch (Exception e) when (e is NoMetadataException or SatelliteAssemblyException)
        {
            return null;
        }
        catch (BadImageFormatException e)
        {
            problems.Add($"{e.Message} (bad dll format)");
        }
        catch (Exception e)
        {
            problems.Add($"cannot read assembly '{file}': {(e.InnerException ?? e).Message}");
        }

        return null;
    }

    // 生成与默认程序集重名的错误信息，列出两个文件的路径和版本。
    private static string Provided(AssemblyImage copy, string provided)
    {
        return $"'{copy.Dll}' ({copy.Identity.Name} {copy.Identity.Version}): " +
               $"this assembly is provided by aix or .NET itself " +
               $"('{provided}', {AssemblyName.GetAssemblyName(provided).Version}) and must not be deployed again";
    }
}
