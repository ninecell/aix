using Aix.Conf;

namespace Aix.Hosting.Configs;

// manifest 格式参见: manifest.toml

internal class Manifest
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // libs 程序集
    public required Dictionary<string, List<string>> Libs { get; init; }

    // 本节点应该加载的程序集
    public required Dictionary<string, List<string>> Apps { get; init; }

    // 从文件中读取 manifest：段名是节点类型，每段一个 assemblies 列表
    // 条目统一成规范的绝对路径:相对路径按 manifest 文件所在目录补全,绝对路径不补全、只规范写法;
    // 跟着写它的那个文件走,不受当前目录和 BASEDIR 影响
    public static Manifest Load(string file)
    {
        var config = Config.Load(file);
        config.TryGet<Dictionary<string, List<string>>>("libs", out var libs);

        // apps 必须有
        var apps = config.Get<Dictionary<string, List<string>>>("apps");
        if (apps.Count == 0)
            throw new Exception("manifest [apps] is empty");

        // 全路径的文件一定有所在目录(只有根路径才没有),这里不会是 null
        var root = Path.GetDirectoryName(Path.GetFullPath(file))!;
        return new Manifest
        {
            Libs = Absolute("libs", libs ?? [], root),
            Apps = Absolute("apps", apps, root)
        };
    }

    // 逐组补全;组名不分大小写(节点类型按它查)
    private static Dictionary<string, List<string>> Absolute(
        string section, Dictionary<string, List<string>> groups, string root)
    {
        var result = new Dictionary<string, List<string>>(NoCase);
        foreach (var (name, files) in groups)
            result.Add(name, [.. files.Select(f => Absolute(section, name, f, root))]);
        return result;
    }

    // 空条目补出来是 manifest 所在目录本身,要到装载时才以"读不了元数据"炸,在这里先拦
    private static string Absolute(string section, string name, string file, string root)
    {
        return string.IsNullOrWhiteSpace(file)
            ? throw new Exception($"manifest [{section}] {name}: empty assembly path")
            : Path.GetFullPath(file, root);
    }
}
