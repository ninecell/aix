namespace Aix.Service.Messaging;

// 在发起调用的服务中处理异步请求的结果。
// 说明：等待 reply 可取得响应，调用失败时则抛出相应异常。
public delegate Task Callback<T>(Task<T> reply) where T : Response;
