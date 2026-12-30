namespace Aix.Service.Messaging;

// 异步请求完成后，发起请求的服务通过此回调处理响应或异常。
// 说明：回调在发起请求的服务邮箱中执行。await reply 可取得响应，或在请求失败时抛出异常。
// 返回的 Task 用于等待回调处理结束。
public delegate Task Callback<T>(Task<T> reply) where T : Response;
