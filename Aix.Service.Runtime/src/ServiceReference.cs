using Aix.Core;
using Proto;

namespace Aix.Service.Runtime;

// 表示指向一个服务实例的引用，可在热更新前后向同一个 Actor 发送请求。
internal sealed partial class ServiceReference(
    ActorSystem system,
    IServiceIdentity identity,
    PID pid
) : IServiceReference
{
    // 接收此引用所发消息的 Actor 地址。
    internal PID Pid { get; } = pid;

    // 通知等待方服务已完成清理，或报告加载上下文释放失败。
    private readonly TaskCompletionSource _retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // 等待 Actor 停止或重启时的清理工作结束。
    // 注意：Stop 成功只表示服务同意停止。此任务完成表示已移除实例登记，不代表程序集已被回收。
    internal Task Retired => _retired.Task;
    // 根据加载上下文的清理结果结束等待，失败时附上上下文编号。
    internal void Retire(long? failedContext)
    {
        if (failedContext is { } id)
            _retired.TrySetException(new InvalidOperationException($"Service context unload failed: {id}"));
        else
            _retired.TrySetResult();
    }

    // 负责向目标地址投递请求的 Actor 系统。
    private ActorSystem System { get; } = system;
    // 目标服务实例的身份。
    public IServiceIdentity Identity { get; } = identity;

    // 返回目标服务的身份文本。
    public override string ToString()
    {
        return $"{Identity}";
    }

    // 比较两个引用的 Actor 地址和服务身份。
    private bool Equals(ServiceReference other)
    {
        return Pid.Equals(other.Pid) && Identity.Equals(other.Identity);
    }

    // 判断另一个对象是否引用相同地址和身份的服务。
    public override bool Equals(object? obj)
    {
        return ReferenceEquals(this, obj) || (obj is ServiceReference other && Equals(other));
    }

    // 根据服务地址和身份计算哈希值。
    public override int GetHashCode()
    {
        return HashCode.Combine(Pid, Identity);
    }

    public static bool operator ==(ServiceReference? left, ServiceReference? right)
    {
        return Equals(left, right);
    }

    public static bool operator !=(ServiceReference? left, ServiceReference? right)
    {
        return !Equals(left, right);
    }
}
