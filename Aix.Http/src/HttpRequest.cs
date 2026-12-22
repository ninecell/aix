using System.Collections.Specialized;
using Aix.Core;

namespace Aix.Http;

// 请求数据独立于连接；即使客户端已超时，服务仍可能在处理这条消息。
public sealed class HttpRequest : IRequest<HttpResponse>
{
    public required string Method { get; init; }
    public required string RawUrl { get; init; }
    public required string Path { get; init; }
    public NameValueCollection Query { get; init; } = new();
    public NameValueCollection Headers { get; init; } = new();
    public byte[] Body { get; init; } = [];
}
