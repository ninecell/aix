namespace Aix.Core;

// 提供服务对象的身份信息。
public interface IService
{
    // 当前服务实例的身份。
    public IServiceIdentity Identity { get; }
}

// 用服务种类和实例标识共同确定一个服务实例。

public interface IServiceIdentity
{
    // 服务声明中的种类名称。
    string Kind { get; }

    // 同一种服务中唯一的实例标识。
    string Uid { get; }
}

// 提供向指定服务实例发送请求的入口。

public interface IServiceReference
{
    // 此引用指向的服务实例的身份。
    IServiceIdentity Identity { get; }

    // 发送请求，不等待响应。
    void Send(IRequest request);

    // 发送请求并返回指定类型的响应，调用失败时抛出异常。
    // 说明：timeout 为 null 时默认等待 5 秒，Timeout.InfiniteTimeSpan 表示不限时。
    // 注意：服务不能用此方法向自己发起请求。等待超时不会撤回已发送的请求。
    Task<T?> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse;
}
