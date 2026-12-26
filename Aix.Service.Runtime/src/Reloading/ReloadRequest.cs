using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

// 报告当前服务是否已切换到新版本。
internal sealed class ReloadResponse(bool ok) : Response(ok);

// 请求服务准备新版本，并等待请求方决定提交或取消。
internal sealed class ReloadRequest(ServiceDefinition baseline, ServiceDefinition definition, Transaction transaction)
    : Request<ReloadResponse>, IPriorityRequest
{
    // 发起更新时使用的服务定义，用于识别过期请求。
    internal ServiceDefinition Baseline { get; } = baseline;
    // 本次准备启用的新服务定义。
    internal ServiceDefinition Definition { get; } = definition;
    // 用于通知准备结果和接收提交决定的对象。
    internal Transaction Transaction { get; } = transaction;
}
