namespace Aix.Conf.Benchmarks;

/// <summary>Get 段绑定基准用的类型（对应 server.toml 的 [rpc] 段）。</summary>
public sealed class RpcOptions
{
    public Dictionary<string, string> Hosts { get; init; } = [];
    public int Ping { get; init; } = 5000;
}
