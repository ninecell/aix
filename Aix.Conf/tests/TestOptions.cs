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

/// <summary>Validate/Sample 的测试段：带 Item 注解，含数组、内嵌字典和值类型必填。</summary>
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

    [Item("连接数", Required = true)] // 值类型：标了必填也不查
    public int Connections { get; init; } = 8;

    [Item("标签")]
    public string[] Tags { get; init; } = ["a", "b"];

    [Item("备注")]
    public string Note { get; init; } = "a\"b\\c\td"; // 默认值带特殊字符，样本里须转义成合法 toml

    [Item("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new()
    {
        ["game"] = "10.0.0.1",
        ["db.server"] = "10.0.0.2", // 键带特殊字符，样本里应加引号
    };

    public string Hidden { get; init; } = "h"; // 没标 Item 也进样本，只是没注释
}

/// <summary>只有带参构造的段：测 Sample 造不出声明默认值时的退路。</summary>
public sealed record NoDefaultOptions(string Label) : Section
{
    public override string SectionName => "nodefault";
}

/// <summary>多行 Desc 的段：换行逐行变 # 注释，空行只出一个 #，不能让换行裸进 toml。</summary>
public sealed record MultilineOptions : Section
{
    public override string SectionName => "multiline";

    [Item("""
        first line

        last line
        """)]
    public string Name { get; init; } = "v";
}

/// <summary>Desc 显式带 \r\n 转义的段：raw string 夹具的行尾随源文件检出行尾变（LF 平台测不到归一），这把归一锁死。</summary>
public sealed record CrlfOptions : Section
{
    public override string SectionName => "crlf";

    [Item("first\r\nsecond")]
    public string Name { get; init; } = "v";
}

/// <summary>标量类型全族的段：char/Guid/日期时间族/TimeSpan/浮点在 FormatValue 里各有分支（日期族不加引号会掉进 IFormattable 出裸串），这里兜住。</summary>
public sealed record ScalarOptions : Section
{
    public override string SectionName => "scalar";

    public char Letter { get; init; } = 'A';
    public bool Flag { get; init; } // false 走 FormatValue 的 bool 分支（true 已由 Hosting 装回间接锁住）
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

/// <summary>样本侧输出规则的段：null 默认值不进样本、元素复杂的数组整个跳过、空数组出 []。</summary>
public sealed record SkipOptions : Section
{
    public override string SectionName => "skip";

    public string? Absent { get; init; } // toml 没有 null：整行不进样本
    public string[] Tags { get; init; } = []; // 空数组装得下一行，出 []
    public NodeOptions[] Nodes { get; init; } = [new() { Name = "n1" }]; // 元素是对象装不进一行，整键跳过
}

/// <summary>无参构造自己抛的段：与 NoDefaultOptions 凑成一对，锁住 Build 取声明默认值的两条构造退路。</summary>
public sealed record ThrowingOptions(string Label) : Section
{
    public override string SectionName => "throwing";

    public ThrowingOptions() : this("unused")
    {
        throw new InvalidOperationException("boom");
    }
}

/// <summary>中文场景：默认值、字典键、说明全用中文。</summary>
public sealed record ChineseOptions : Section
{
    public override string SectionName => "chinese";

    [Item("服务器名，中文照常")]
    public string Name { get; init; } = "游戏服一区";

    [Item("集群表")]
    public Dictionary<string, string> Cluster { get; init; } = new() { ["中心"] = "10.0.0.1" };
}
