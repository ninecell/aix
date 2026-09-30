namespace Loshu.Config.Tests;

public enum NodeType
{
    Game,
    Battle,
}

/// <summary>约定段名：NodeOptions → node。</summary>
public sealed record NodeOptions
{
    public string Name { get; init; } = "";
    public int Id { get; init; }
    public NodeType Type { get; init; } = NodeType.Game;
    public string Platform { get; init; } = "pc";
    public bool IsDev { get; init; }
    public int Admin { get; init; } = 8080;
}

/// <summary>命名子项段：datasource.main / datasource.minor。</summary>
public sealed record DataSourceOptions
{
    public Dictionary<string, ConnectionOptions> Sources { get; init; } = [];
}

/// <summary>main 与 minor 共用：各自没写的键走默认值。</summary>
public sealed record ConnectionOptions
{
    public string Host { get; init; } = "";
    public string Credential { get; init; } = "";
    public string Database { get; init; } = "";
    public string[] Diversion { get; init; } = [];
    public int Connections { get; init; } = 8;
    public string DataFile { get; init; } = "";
}

/// <summary>内联表段：rpc.hosts。</summary>
public sealed record RpcOptions
{
    public Dictionary<string, string> Hosts { get; init; } = [];
    public int Ping { get; init; } = 5000;
}

/// <summary>server.toml 中不存在的段：绑定默认值兜底用。</summary>
public sealed record GatewayOptions
{
    public string Protocol { get; init; } = "TCP";
    public string Addr { get; init; } = "0.0.0.0:0";
    public int Capacity { get; init; } = 1000;
}
