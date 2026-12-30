using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Core;
using Aix.Service.Messaging;

namespace Aix.Service.Runtime;

// 为当前版本的服务查找并调用业务请求的处理方法。

internal sealed partial class ServiceRuntime
{
    // 按请求的实际类型保存当前版本的处理方法和结果读取方式。
    private readonly Dictionary<Type, Handler> _handlers;


    // 为服务的业务请求建立处理方法表，并检查方法签名是否有效。
    // 说明：只检查接收一个 IRequest 参数的公共实例方法，包括继承的方法，但不包括生命周期方法。
    // 注意：参数须为具体的非泛型请求类型，每种类型只能对应一个方法。
    // 注意：请求声明了响应类型 T 时，处理方法必须返回 Task<T>，否则必须返回 Task。
    private static Dictionary<Type, Handler> BuildHandlers(Type service)
    {
        var table = new Dictionary<Type, Handler>();

        foreach (var method in service.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            var ps = method.GetParameters();
            if (ps.Length != 1) continue;
            var firstParam = ps[0].ParameterType;

            // 有些请求直接实现 IRequest<T>，不能只检查是否继承 Request。
            if (!typeof(IRequest).IsAssignableFrom(firstParam)) continue;
            // 生命周期请求由 Actor 单独处理，不按业务方法的签名校验。
            if (typeof(ILifecycleRequest).IsAssignableFrom(firstParam)) continue;

            var isRequest = firstParam.IsAbstract || firstParam.IsGenericType ||
                            firstParam == typeof(Request);
            if (isRequest)
                throw new Exception(
                    $"invalid handler method: {service.Name}.{method.Name}: {firstParam.Name} must be specific Request class");

            Handler handler;
            var responseType = ResponseType(firstParam);

            if (responseType is not null)
            {
                var expected = typeof(Task<>).MakeGenericType(responseType);
                if (method.ReturnType != expected)
                    throw new Exception(
                        $"invalid handler method: {service.Name}.{method.Name}: must return Task<{responseType.Name}>");
                handler = new Handler(method, method.ReturnType.GetProperty("Result")!);
            }
            else
            {
                if (method.ReturnType != typeof(Task))
                    throw new Exception(
                        $"invalid handler method: {service.Name}.{method.Name} must return Task<Response?>.");
                handler = new Handler(method, null);
            }

            // 同一请求类型如果匹配多个方法，就无法唯一确定要调用哪一个。
            if (!table.TryAdd(firstParam, handler))
                throw new Exception(
                    $"invalid handler method:{service.FullName}: each 'Request' class can only be used by one method: {firstParam.Name}");
        }

        return table;
    }

    // 读取 Request<T> 基类或 IRequest<T> 接口声明的响应类型，未声明时返回 null。
    private static Type? ResponseType(Type messageType)
    {
        for (var t = messageType.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Request<>))
                return t.GetGenericArguments()[0];
        return messageType.GetInterfaces()
            .SingleOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IRequest<>))
            ?.GetGenericArguments()[0];
    }

    // 按请求的实际类型调用服务方法，返回处理结果或 null。
    // 注意：只匹配完全相同的类型，不会改用接收基类参数的方法。仅返回 Task 的方法不能用于需要响应的请求。
    internal async Task<IResponse?> Invoke(IRequest request, bool expectsReply)
    {
        var requestType = request.GetType();
        if (!_handlers.TryGetValue(requestType, out var handler))
            throw new Exception($"no handler found for {requestType}");

        var responseType = handler.Result;
        // 调用方正在等待响应时，不能执行只支持 Send 的方法，否则只会等到超时。
        if (responseType is null && expectsReply)
            throw new Exception($"{request.GetType().Name} only support 'Send()' method.");

        object raw;
        try
        {
            // 处理方法按约定返回非空任务，返回类型已在建表时检查。
            raw = handler.Method.Invoke(Service, [request])!;
        }
        catch (TargetInvocationException e)
        {
            // 反射调用会包装原始异常。重新抛出内部异常以保留业务调用栈和错误类型。
            ExceptionDispatchInfo.Capture(e.InnerException!).Throw();
            throw;
        }

        var task = (Task)raw;
        await task;
        return (IResponse?)handler.Result?.GetValue(task);
    }

    // 保存处理方法和读取异步结果的属性，避免每次请求都重新查找。
    // 说明：只支持 Send 的方法没有结果属性。
    private sealed record Handler(MethodInfo Method, PropertyInfo? Result);
}
