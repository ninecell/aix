namespace Aix.Conf.Tests;

// 用来验证配置中的小写名称能否匹配枚举成员。
public enum NodeType
{
    Game,
    Battle
}

/// <summary>把 [node] 读成对象，验证名称、端口和枚举等属性的类型转换。</summary>
public sealed record NodeOptions
{
    public string Name { get; init; } = "";
    public int Id { get; init; }
    public NodeType Type { get; init; } = NodeType.Game;
    public string Platform { get; init; } = "pc";
    public bool IsDev { get; init; }
    public int Admin { get; init; } = 8080;
}

/// <summary>表示两个数据源共用的连接配置，用于检查各段未指定的属性是否保留默认值。</summary>
public sealed record ConnectionOptions
{
    public string Host { get; init; } = "";
    public string Credential { get; init; } = "";
    public string Database { get; init; } = "";
    public string[] Diversion { get; init; } = [];
    public int Connections { get; init; } = 8;
    public string DataFile { get; init; } = "";
}

/// <summary>验证读取 [rpc] 段时，能否把 hosts 内联表转成以主机名为键的地址字典。</summary>
public sealed record RpcOptions
{
    public Dictionary<string, string> Hosts { get; init; } = [];
    public int Ping { get; init; } = 5000;
}

/// <summary>表示网关配置，用于验证读取 server.toml 中不存在的 [gateway] 段时的行为。</summary>
public sealed record GatewayOptions
{
    public string Protocol { get; init; } = "TCP";
    public string Addr { get; init; } = "0.0.0.0:0";
    public int Capacity { get; init; } = 1000;
}

/// <summary>验证读取 [extra] 段时，未匹配到属性的键会保存在 Extra 中。</summary>
public sealed record ExtraOptions : Section
{
    public override string SectionName => "extra";

    public string Name { get; init; } = "";
}

/// <summary>用同一组属性验证必填校验和样本输出，覆盖数组、字典及标为必填的数值。</summary>
public sealed record TemplateOptions : Section
{
    public override string SectionName => "tpl";

    [Item("服务器名", Required = true)]
    public string Name { get; init; } = "";

    [Item("服务地址", Required = true)]
    public string Host { get; init; } = "";

    [Item("平台")]
    public string Platform { get; init; } = "pc";

    [Item("节点类型")]
    public NodeType Type { get; init; } = NodeType.Game;

    [Item("连接数", Required = true)] // 样本中要标明必填，但校验时 0 也算有值。
    public int Connections { get; init; } = 8;

    [Item("标签")]
    public string[] Tags { get; init; } = ["a", "b"];

    [Item("备注")]
    public string Note { get; init; } = "a\"b\\c\td"; // 引号、反斜杠和制表符在样本中都需要转义。

    [Item("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new()
    {
        ["game"] = "10.0.0.1",
        ["db.server"] = "10.0.0.2", // 给键加引号，避免点被解析为层级分隔符。
    };

    public string Hidden { get; init; } = "h"; // 没标 Item 也进样本，只是没注释
}

/// <summary>模拟没有无参构造函数的配置段，验证样本能否改用现有实例的值。</summary>
public sealed record NoDefaultOptions(string Label) : Section
{
    public override string SectionName => "nodefault";
}

/// <summary>用含空行的多行说明验证样本中的每一行都带有注释标记。</summary>
public sealed record MultilineOptions : Section
{
    public override string SectionName => "multiline";

    [Item("""
        first line

        last line
        """)]
    public string Name { get; init; } = "v";
}

/// <summary>验证生成样本时，配置项说明的每一行都带有注释标记，且没有多余的回车符。
/// 说明：显式写出 \r\n，避免测试受源文件换行格式影响。</summary>
public sealed record CrlfOptions : Section
{
    public override string SectionName => "crlf";

    [Item("first\r\nsecond")]
    public string Name { get; init; } = "v";
}

/// <summary>用多种标量默认值检查样本中的引号、日期时间格式和数值表示。</summary>
public sealed record ScalarOptions : Section
{
    public override string SectionName => "scalar";

    public char Letter { get; init; } = 'A';
    public bool Flag { get; init; } // 确认 false 在样本中写成小写且不带引号。
    public Guid Id { get; init; } = new("0123456789abcdef0123456789abcdef");
    public DateTime Moment { get; init; } = new(2026, 11, 7, 9, 30, 5, DateTimeKind.Utc);
    public DateTimeOffset Shifted { get; init; } = new(2026, 11, 7, 9, 30, 5, TimeSpan.FromHours(8));
    public DateOnly Day { get; init; } = new(2026, 11, 7);
    public TimeOnly Clock { get; init; } = new(9, 30, 5);
    public TimeSpan Span { get; init; } = new(1, 2, 3);
    public double Ratio { get; init; } = 1.5;
    public decimal Amount { get; init; } = 12.75m;
    public long Big { get; init; } = 9_000_000_000L;
}

/// <summary>对比空值、空数组和对象数组，检查哪些配置项应保留在样本中。</summary>
public sealed record SkipOptions : Section
{
    public override string SectionName => "skip";

    public string? Absent { get; init; } // TOML 不支持 null，应略去此项。
    public string[] Tags { get; init; } = []; // 空数组可以写成 []。
    public NodeOptions[] Nodes { get; init; } = [new() { Name = "n1" }]; // 不支持内联的对象数组应整项略去。
}

/// <summary>模拟无参构造函数存在但调用失败的配置段，验证样本仍能使用现有实例的值。</summary>
public sealed record ThrowingOptions(string Label) : Section
{
    public override string SectionName => "throwing";

    public ThrowingOptions() : this("unused")
    {
        throw new InvalidOperationException("boom");
    }
}

/// <summary>验证生成并重新加载样本时，中文值和键名能否保持不变，以及样本是否保留中文说明。</summary>
public sealed record ChineseOptions : Section
{
    public override string SectionName => "chinese";

    [Item("服务器名，中文照常")]
    public string Name { get; init; } = "游戏服一区";

    [Item("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new() { ["中心"] = "10.0.0.1" };
}
