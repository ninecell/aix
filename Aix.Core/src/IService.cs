namespace Aix.Core;

public interface IService
{
    public IServiceIdentity Identity { get; }
}

// service 身份标志

public interface IServiceIdentity
{
    // service kind
    string Kind { get; }

    // 服务身份ID, 相同 Kind 内唯一
    string Uid { get; }
}

// 服务实例的引用，用来发消息

public interface IServiceReference
{
    IServiceIdentity Identity { get; }

    void Send(IRequest request);

    Task<T?> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse;
}
