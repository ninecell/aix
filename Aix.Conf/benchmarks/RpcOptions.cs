namespace Aix.Conf.Benchmarks;

/// <summary>表示 server.toml 中的 [rpc] 段，用于测量把整段配置读成对象的开销。</summary>
public sealed class RpcOptions
{
    // 把主机名映射到地址，使整段读取基准包含字典转换的开销。
    public Dictionary<string, string> Hosts { get; init; } = [];
    // 探测间隔，未配置时保留默认值。
    public int Ping { get; init; } = 5000;
}
