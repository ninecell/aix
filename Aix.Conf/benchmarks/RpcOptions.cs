namespace Aix.Conf.Benchmarks;

/// <summary>Get 段绑定基准用的类型（对应 server.toml 的 [rpc] 段）。</summary>
public sealed class RpcOptions
{
    // 把主机名映射到地址，使整段读取基准包含字典转换的开销。
    public Dictionary<string, string> Hosts { get; init; } = [];
    // 探测间隔，未配置时保留默认值。
    public int Ping { get; init; } = 5000;
}
