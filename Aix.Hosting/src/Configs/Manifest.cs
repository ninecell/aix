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
    public static Manifest Load(string file)
    {
        var config = Config.Load(file);
        config.TryGet<Dictionary<string, List<string>>>("libs", out var libs);

        // apps 必须有
        var apps = config.Get<Dictionary<string, List<string>>>("apps");
        if (apps.Count == 0)
            throw new Exception("manifest [apps] is empty");

        return new Manifest
        {
            Libs = new Dictionary<string, List<string>>(libs ?? [], NoCase),
            Apps = new Dictionary<string, List<string>>(apps, NoCase)
        };
    }
}
