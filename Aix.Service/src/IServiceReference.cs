using Aix.Service.Messaging;

namespace Aix.Service;

// 服务实例的引用，用来发消息

public interface IServiceReference
{
    string Kind { get; }

    ServiceIdentity Identity { get; }

    void Send(Request request);

    Task<Response?> Request(Request request, TimeSpan? timeout);
}
