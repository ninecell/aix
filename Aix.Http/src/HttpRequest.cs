using System.Collections.Specialized;
using Aix.Core;

namespace Aix.Http;

// 服务通过这条消息接收客户端请求，并用 HttpResponse 回信。
// 说明：请求头、查询参数和正文都已复制。即使服务器不再等待回信，服务仍可读取这些数据。
public sealed class HttpRequest : IRequest<HttpResponse>
{
    // 客户端使用的请求方法。
    public required string Method { get; init; }
    // 客户端发送的原始请求地址，保留查询字符串。
    public required string RawUrl { get; init; }
    // 请求地址中的绝对路径，不含查询字符串。
    public required string Path { get; init; }
    // 解析后的查询参数，同名参数可有多个值。
    public NameValueCollection Query { get; init; } = new();
    // 随请求发送的头字段。
    public NameValueCollection Headers { get; init; } = new();
    // 请求正文的原始字节，不与后续请求共用缓冲区。
    public byte[] Body { get; init; } = [];
}
