using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

internal sealed class ServiceReference(
    // proto.actor ActorSystem
    ActorSystem system,
    string kind,
    ServiceIdentity identity,
    PID pid
) : IServiceReference
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    private PID Pid { get; } = pid;

    private ActorSystem System { get; } = system;
    public string Kind { get; } = kind;
    public ServiceIdentity Identity { get; } = identity;

    public void Send(Request request)
    {
        // TODO: 使用 MemoryPack 打包数据，进行去类型化
        System.Root.Send(Pid, request);
    }

    public Task<Response?> Request(Request request, TimeSpan? timeout)
    {
        // TODO: 使用 MemoryPack 打包数据，进行去类型化
        return System.Root.RequestAsync<Response?>(Pid, request, timeout ?? DefaultTimeout);
    }

    public override string ToString()
    {
        return $"{Kind}.{Identity}";
    }
}
