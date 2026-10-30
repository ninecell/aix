using Aix.Conf;

namespace Aix.Hosting.Configs;

// server.toml 中的 [server] section 配置
// ReSharper disable once ClassNeverInstantiated.Global
public sealed record ServerSection : Section
{
    public const string ConfigSectionName = "server";

    // server type
    public string Type { get; init; } = "";

    // server id
    public int Id { get; init; }

    // server name
    public string Name { get; init; } = "";

    // admin port
    public int AdminPort { get; init; }

    // 是否后台运行
    public bool Daemon { get; init; }

    // 要加载的程序清单配置文件
    public string Manifest { get; init; } = "";

    // 校验 [server] 配置是否合法
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Type))
            throw new Exception("'server.type' is required.");
        if (string.IsNullOrWhiteSpace(Name))
            throw new Exception("'server.name' is required.");
        if (string.IsNullOrWhiteSpace(Manifest))
            throw new Exception("'server.manifest' is required.");
        if (Id <= 0)
            throw new Exception("'server.id' must be greater than 0.");
        if (AdminPort <= 0)
            throw new Exception("'server.adminPort' must be greater than 0.");
    }
}
