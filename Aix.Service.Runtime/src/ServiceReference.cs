using Aix.Core;
using Proto;

namespace Aix.Service.Runtime;

internal sealed class ServiceReference(
    // proto.actor ActorSystem
    ActorSystem system,
    IServiceIdentity identity,
    PID pid
) : IServiceReference
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    internal PID Pid { get; } = pid;

    private ActorSystem System { get; } = system;
    public IServiceIdentity Identity { get; } = identity;

    public void Send(IRequest request)
    {
        // TODO: 使用 MemoryPack 打包数据，进行去类型化
        System.Root.Send(Pid, request);
    }

    public Task<T?> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse
    {
        // TODO: 使用 MemoryPack 打包数据，进行去类型化
        return System.Root.RequestAsync<T?>(Pid, request, timeout ?? DefaultTimeout);
    }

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
