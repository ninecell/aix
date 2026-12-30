using Aix.Core;

namespace Aix.Service.Messaging;

// 服务响应的基类，用 Ok 表示请求是否处理成功。
public abstract class Response(bool ok) : IResponse
{
    // 表示本次请求是否处理成功。
    public bool Ok { get; } = ok;
}
