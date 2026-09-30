namespace Loshu.Config.Tests;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

/// <summary>按约定推导段名：GatewayOptions → gateway。</summary>
public sealed record GatewayOptions
{
    public string Protocol { get; init; } = "TCP";
    public string Addr { get; init; } = "0.0.0.0:0";
    public int Capacity { get; init; } = 1000;
    public bool NoDelay { get; init; }
}

public sealed record LoggerOptions
{
    public LogLevel Level { get; init; } = LogLevel.Info;
    public bool Sql { get; init; }
}

/// <summary>显式段名：ems（类型名推导结果相同，验证特性优先）。</summary>
[ConfigSection("ems")]
public sealed record EmsOptions
{
    public bool Protect { get; init; } = true;
    public PersistOptions Persist { get; init; } = new();
}

public sealed record PersistOptions
{
    public bool Immediate { get; init; }
    public int Interval { get; init; } = 10;
}

/// <summary>命名子项场景：datasource.sources.main.host。</summary>
public sealed record DataSourceOptions
{
    public Dictionary<string, ConnectionOptions> Sources { get; init; } = [];
}

public sealed record ConnectionOptions
{
    public string Host { get; init; } = "";
    public int Connections { get; init; } = 8;
}
