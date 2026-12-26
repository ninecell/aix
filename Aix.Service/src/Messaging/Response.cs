using Aix.Core;

namespace Aix.Service.Messaging;

// 提供服务响应的公共基类。
public abstract class Response(bool ok) : IResponse
{
    // 表示本次请求是否处理成功。
    public bool Ok { get; } = ok;
}
