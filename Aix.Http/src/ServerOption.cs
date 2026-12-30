namespace Aix.Http;

// 配置服务器的监听地址、并发处理数量和请求正文上限。
public sealed record ServerOption(
    // 监听的主机名或地址。
    string Host = "127.0.0.1",
    // 监听端口。
    int Port = 8080,
    // 并行处理请求的监听循环数量，每个循环一次处理一个请求。
    // 注意：必须大于零。此值不是目标服务的并发上限，因为等待回信超时后服务仍可能继续处理请求。
    int Workers = 8,
    // 单个请求允许的最大正文字节数，超过上限的请求返回 413。
    // 注意：取值必须非负且小于 Array.MaxLength，每个监听循环会预留 MaxBodySize + 1 字节。
    int MaxBodySize = 64 * 1024
)
{
    // 返回“主机:端口”格式的监听地址，不含协议前缀。
    public string Address()
    {
        return $"{Host}:{Port}";
    }
}
