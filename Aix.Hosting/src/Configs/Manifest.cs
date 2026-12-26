using Aix.Conf;

namespace Aix.Hosting.Configs;

// 记录节点可用的公共库和各类节点的应用程序集。

internal class Manifest
{
    // 清单中的组名和节点类型均不区分大小写。
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 按组名列出的公共库程序集路径。
    public required Dictionary<string, List<string>> Libs { get; init; }

    // 按节点类型列出的应用程序集路径。
    public required Dictionary<string, List<string>> Apps { get; init; }

    // 读取程序集清单文件，将各组文件路径转换为规范的绝对路径。
    // 说明：[apps] 必须存在且至少包含一组，[libs] 可以省略。
    // 注意：相对路径以清单文件所在目录为准，不受当前目录或 BASEDIR 影响。
    public static Manifest Load(string file)
    {
        var config = Config.Load(file);
        config.TryGet<Dictionary<string, List<string>>>("libs", out var libs);

        var apps = config.Get<Dictionary<string, List<string>>>("apps");
        if (apps.Count == 0)
            throw new Exception("manifest [apps] is empty");

        // 清单文件已成功读取，其绝对路径不是根目录，因此一定有父目录。
        var root = Path.GetDirectoryName(Path.GetFullPath(file))!;
        return new Manifest
        {
            Libs = Absolute("libs", libs ?? [], root),
            Apps = Absolute("apps", apps, root)
        };
    }

    // 将各组中的文件名转换为绝对路径，保留不区分大小写的组名查询。
    private static Dictionary<string, List<string>> Absolute(
        string section, Dictionary<string, List<string>> groups, string root)
    {
        var result = new Dictionary<string, List<string>>(NoCase);
        foreach (var (name, files) in groups)
            result.Add(name, [.. files.Select(f => Absolute(section, name, f, root))]);
        return result;
    }

    // 返回单个程序集文件的绝对路径，路径为空时报告所在段和组名。
    // 说明：空路径会被解析为清单所在目录，必须在转换前拒绝。
    private static string Absolute(string section, string name, string file, string root)
    {
        return string.IsNullOrWhiteSpace(file)
            ? throw new Exception($"manifest [{section}] {name}: empty assembly path")
            : Path.GetFullPath(file, root);
    }
}
