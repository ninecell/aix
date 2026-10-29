namespace Aix.Conf.Tests;

public enum NodeType
{
    Game,
    Battle
}

/// <summary>node 段的读取类型。</summary>
public sealed record NodeOptions
{
    public string Name { get; init; } = "";
    public int Id { get; init; }
    public NodeType Type { get; init; } = NodeType.Game;
    public string Platform { get; init; } = "pc";
    public bool IsDev { get; init; }
    public int Admin { get; init; } = 8080;
}

/// <summary>datasource.main / datasource.minor 共用：各自没写的键走默认值。</summary>
public sealed record ConnectionOptions
{
    public string Host { get; init; } = "";
    public string Credential { get; init; } = "";
    public string Database { get; init; } = "";
    public string[] Diversion { get; init; } = [];
    public int Connections { get; init; } = 8;
    public string DataFile { get; init; } = "";
}

/// <summary>rpc 段的读取类型，hosts 是键不定的内联表。</summary>
public sealed record RpcOptions
{
    public Dictionary<string, string> Hosts { get; init; } = [];
    public int Ping { get; init; } = 5000;
}

/// <summary>server.toml 里不存在的段：测缺段报错用。</summary>
public sealed record GatewayOptions
{
    public string Protocol { get; init; } = "TCP";
    public string Addr { get; init; } = "0.0.0.0:0";
    public int Capacity { get; init; } = 1000;
}

/// <summary>继承 ConfigSectionBase 的段：没对上属性的键收进 Extra。</summary>
public sealed record ExtraOptions : ConfigSectionBase
{
    public string Name { get; init; } = "";
}
