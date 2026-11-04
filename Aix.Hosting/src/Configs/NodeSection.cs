using Aix.Conf;

namespace Aix.Hosting.Configs;

// 节点配置(conf/<name>.toml)中的 [node] section
// ReSharper disable once ClassNeverInstantiated.Global
public sealed record NodeSection : Section
{
    public const string ConfigName = "node";

    // server type
    public string Type { get; init; } = "";

    // server id
    public int Id { get; init; }

    // server name
    public string Name { get; init; } = "";

    // start mode(从命令行传入;配置文件里写了会被命令行的值覆盖)
    public string Mode { get; init; } = Modes.Run;

    // admin port
    public int AdminPort { get; init; }

    // 是否后台运行
    public bool Daemon { get; init; }

    // 要加载的程序清单配置文件
    public string Manifest { get; init; } = "";

    // 校验 [node] 配置是否合法
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Type))
            throw new Exception("'node.type' is required.");
        if (string.IsNullOrWhiteSpace(Name))
            throw new Exception("'node.name' is required.");
        if (string.IsNullOrWhiteSpace(Manifest))
            throw new Exception("'node.manifest' is required.");
        if (Id <= 0)
            throw new Exception("'node.id' must be greater than 0.");
        if (AdminPort <= 0)
            throw new Exception("'node.adminPort' must be greater than 0.");
    }
}
