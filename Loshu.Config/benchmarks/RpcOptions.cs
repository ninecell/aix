namespace Loshu.Config.Benchmarks;

/// <summary>Bind 基准用的绑定类型（段名按约定推导为 rpc，对应 server.toml 的 [rpc] 段）。</summary>
public sealed class RpcOptions
{
    public Dictionary<string, string> Hosts { get; init; } = [];
    public int Ping { get; init; } = 5000;
}
