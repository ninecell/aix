using Aix.Core;
using Proto;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceReference(
    // proto.actor ActorSystem
    ActorSystem system,
    IServiceIdentity identity,
    PID pid
) : IServiceReference
{
    internal PID Pid { get; } = pid;

    // Stop 回信只表示接受停止；收到 Stopped 并释放业务环境后才能结束节点。
    private readonly TaskCompletionSource _retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Retired => _retired.Task;
    internal void Retire(long? failedContext)
    {
        if (failedContext is { } id)
            _retired.TrySetException(new InvalidOperationException($"Service context unload failed: {id}"));
        else
            _retired.TrySetResult();
    }

    private ActorSystem System { get; } = system;
    public IServiceIdentity Identity { get; } = identity;

    public override string ToString()
    {
        return $"{Identity}";
    }

    private bool Equals(ServiceReference other)
    {
        return Pid.Equals(other.Pid) && Identity.Equals(other.Identity);
    }

    public override bool Equals(object? obj)
    {
        return ReferenceEquals(this, obj) || (obj is ServiceReference other && Equals(other));
    }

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
