using Aix.Conf;

namespace Aix.Hosting;

// 对应于 server.toml 中的 [server] 章节的配置

[ConfigSection("server")]
public sealed record ServerConfig : ConfigSectionBase
{
    // server type
    public string Type { get; init; } = "";

    // server id
    public int Id { get; init; }

    // server name
    public string Name { get; init; } = "";

    // admin port
    public int Admin { get; init; }

    // 是否后台运行
    public bool Daemon { get; init; }
}
