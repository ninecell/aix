using Aix.Service.Messaging;

namespace Aix.Demo;

// echo 消息对: 给 agent 的回声逻辑当载体, 也是 demo 里 request/response 的最小样例
public sealed class EchoRequest : Request<EchoResponse>
{
    public required string Text { get; init; }
}

public sealed class EchoResponse() : Response(true)
{
    // 原样返回的内容
    public required string Text { get; init; }

    // 这是第几次 echo (来自 agent 的状态计数)
    public int Count { get; init; }
}
