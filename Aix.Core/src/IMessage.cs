namespace Aix.Core;

// 标识服务之间传递的请求和响应。

public interface IMessage;

// 表示可以发送给服务的请求。
public interface IRequest : IMessage;

// 指定请求期望收到的响应类型 T。
public interface IRequest<T> : IRequest where T : IResponse;

// 表示服务返回的响应。
public interface IResponse : IMessage;
