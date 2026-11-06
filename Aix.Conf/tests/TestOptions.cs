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

/// <summary>继承 Section 的段：没对上属性的键收进 Extra。</summary>
public sealed record ExtraOptions : Section
{
    public override string SectionName => "extra";

    public string Name { get; init; } = "";
}

/// <summary>Validate/Template 的测试段：带 Desc 注解，含数组、内嵌字典和值类型必填。</summary>
public sealed record TemplateOptions : Section
{
    public override string SectionName => "tpl";

    [Desc("服务器名", Required = true)]
    public string Name { get; init; } = "";

    [Desc("服务地址", Required = true)]
    public string Host { get; init; } = "";

    [Desc("平台")]
    public string Platform { get; init; } = "pc";

    [Desc("节点类型")]
    public NodeType Type { get; init; } = NodeType.Game;

    [Desc("连接数", Required = true)] // 值类型：标了必填也不查
    public int Connections { get; init; } = 8;

    [Desc("标签")]
    public string[] Tags { get; init; } = ["a", "b"];

    [Desc("备注")]
    public string Note { get; init; } = "a\"b\\c\td"; // 默认值带特殊字符，模板里须转义成合法 toml

    [Desc("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new()
    {
        ["game"] = "10.0.0.1",
        ["db.server"] = "10.0.0.2", // 键带特殊字符，模板里应加引号
    };

    public string Hidden { get; init; } = "h"; // 无 Desc 也进模板，只是没注释
}

/// <summary>只有带参构造的段：测 Template 造不出声明默认值时的退路。</summary>
public sealed record NoDefaultOptions(string Label) : Section
{
    public override string SectionName => "nodefault";
}

/// <summary>中文场景：默认值、字典键、说明全用中文。</summary>
public sealed record ChineseOptions : Section
{
    public override string SectionName => "chinese";

    [Desc("服务器名，中文照常")]
    public string Name { get; init; } = "游戏服一区";

    [Desc("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new() { ["中心"] = "10.0.0.1" };
}
