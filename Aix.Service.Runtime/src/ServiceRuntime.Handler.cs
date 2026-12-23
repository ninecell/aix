using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Core;
using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

// runtime request handler binding

internal sealed partial class ServiceRuntime
{
    // Request -> Method 对照表，用来支持根据 Request 类型来分发请求到具体函数
    // key: typeof(request), value: method of service instance
    private readonly Dictionary<Type, Handler> _handlers;


    // 扫描规矩,违反任何一条,启动/换手当场炸:
    //   1. public 实例方法(含继承来的),恰好一个参数
    //   2. 参数是具体消息类型(非抽象/非泛型基类/非 Request 本身),Request 子类,非生命周期
    //   3. 形状二选一:Request<T> → Task<T>(配对回信);裸 Request → 裸 Task(Send 消息)
    //   4. 一个消息类型恰好一个方法
    private static Dictionary<Type, Handler> BuildHandlers(Type service)
    {
        var table = new Dictionary<Type, Handler>();

        foreach (var method in service.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            var ps = method.GetParameters();
            if (ps.Length != 1) continue;
            var firstParam = ps[0].ParameterType;

            // 管理端的 HttpRequest 直接实现 IRequest<HttpResponse>，不继承业务 Request。
            if (!typeof(IRequest).IsAssignableFrom(firstParam)) continue;
            // 参数是 LifecycleRequest 的方法: 过滤掉，由 runtime 接管调用
            if (typeof(ILifecycleRequest).IsAssignableFrom(firstParam)) continue;

            var isRequest = firstParam.IsAbstract || firstParam.IsGenericType ||
                            firstParam == typeof(Request);
            if (isRequest)
                throw new Exception(
                    $"invalid handler method: {service.Name}.{method.Name}: {firstParam.Name} must be specific Request class");

            Handler handler;
            // 获取 Request 泛型上申明的 Response 类型
            var responseType = ResponseType(firstParam);

            // 声明了回信:返回必须严格 Task<T>
            if (responseType is not null)
            {
                var expected = typeof(Task<>).MakeGenericType(responseType);
                if (method.ReturnType != expected)
                    throw new Exception(
                        $"invalid handler method: {service.Name}.{method.Name}: must return Task<{responseType.Name}>");
                handler = new Handler(method, method.ReturnType.GetProperty("Result")!);
            }
            // 没声明回信 = Send 消息:返回必须裸 Task
            else
            {
                if (method.ReturnType != typeof(Task))
                    throw new Exception(
                        $"invalid handler method: {service.Name}.{method.Name} must return Task<Response?>.");
                handler = new Handler(method, null);
            }

            // 每个 Request 对象，只能被一个方法消费
            // 否则会导致消息不知道该投递给哪个方法的问题
            if (!table.TryAdd(firstParam, handler))
                throw new Exception(
                    $"invalid handler method:{service.FullName}: each 'Request' class can only be used by one method: {firstParam.Name}");
        }

        return table;
    }

    // 沿基类链找 Request<T>:AdminRequest : Request<AdminResponse> → AdminResponse;没有则 null
    private static Type? ResponseType(Type messageType)
    {
        for (var t = messageType.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Request<>))
                return t.GetGenericArguments()[0];
        return messageType.GetInterfaces()
            .SingleOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IRequest<>))
            ?.GetGenericArguments()[0];
    }

    // 调用 handler 方法
    internal async Task<IResponse?> Invoke(IRequest request, bool expectsReply)
    {
        var requestType = request.GetType();
        if (!_handlers.TryGetValue(requestType, out var handler))
            throw new Exception($"no handler found for {requestType}");

        var responseType = handler.Result;
        // Send 消息(未声明回信)却有人在等回复:调用点与声明对不上,先炸,
        // 经 Dispatch 现有 Fail 路径回给对方,别让它傻等到超时
        if (responseType is null && expectsReply)
            throw new Exception($"{request.GetType().Name} only support 'Send()' method.");

        object raw;
        try
        {
            // 调用 _service 实例上的 method 方法
            raw = handler.Method.Invoke(Service, [request])!;
        }
        catch (TargetInvocationException e)
        {
            // 拆掉反射包装,业务异常原样交给上层 catch → Fail
            ExceptionDispatchInfo.Capture(e.InnerException!).Throw();
            throw;
        }

        var task = (Task)raw;
        await task;
        return (IResponse?)handler.Result?.GetValue(task);
    }

    // 一条表目:方法本体 + 缓存好的 Task<T>.Result 属性(派发是热路径,别每条消息再 GetProperty)
    private sealed record Handler(MethodInfo Method, PropertyInfo? Result);
}
