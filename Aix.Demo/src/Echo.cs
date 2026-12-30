using Aix.Service.Messaging;

namespace Aix.Demo;

// 请求回声服务原样返回一段文本。
public sealed class EchoRequest : Request<EchoResponse>
{
    // 需要原样返回的文本。
    public required string Text { get; init; }
}

// 回声服务的响应，包含请求原文和累计处理的请求数。
public sealed class EchoResponse() : Response(true)
{
    // 与请求内容相同的文本。
    public required string Text { get; init; }

    // 服务累计处理的回声请求数，包含本次请求。
    public int Count { get; init; }
}
