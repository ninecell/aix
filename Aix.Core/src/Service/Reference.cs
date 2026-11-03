using System.Collections.Concurrent;
using Aix.Core.Messaging;
using Proto;

namespace Aix.Core.Service;

// 服务引用。
public partial class Reference : Message
{
    // reference cache
    private static readonly ConcurrentDictionary<(string, Identity), Reference> Cache = new();

    // internal 构造：PID 是 proto.actor 的类型，不能出现在公共 API(硬性边界 #1)。
    internal Reference(string kind, Identity identity, PID pid)
    {
        Kind = kind;
        Identity = identity;
        Pid = pid;
    }

    #region Properties

    public string Kind { get; init; }

    // 服务实例唯一标识(identity 的字符串形式)。
    public Identity Identity { get; }

    // 实例的 actor 地址。internal：PID 是 proto.actor 的类型，不进公共 API。
    internal PID Pid { get; }

    #endregion

    #region static api methods

    public static bool Exists(string kind, Identity identity) => Cache.TryGetValue((kind, identity), out _);

    // get the reference of a service type
    public static Reference Of<T>(Identity identity) where T : ServiceBase
    {
        var type = typeof(T);
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"No service metadata found for {type.Name}");

        if (!Cache.TryGetValue((meta.Kind, identity), out var reference))
            throw new Exception($"No service reference found for {type.Name}");

        return reference;
    }

    internal static Reference? Get(string kind, Identity identity)
    {
        return Cache.TryGetValue((kind, identity), out var reference) ? reference : null;
    }

    internal static Reference GetOrAdd(string kind, Identity identity, PID pid)
        => Cache.GetOrAdd((kind, identity), _ => new(kind, identity, pid));

    public static void Add(Reference r) => Cache.TryAdd((r.Kind, r.Identity), r);

    #endregion


    #region message api methods

    // 发送一条消息到目标服务，不等待返回结果
    public void Send(Request req) => Send(this.Pid, req);


    // 对目标服务发起调用，等待并在回调中处理返回结果
    // 不会阻塞当前服务，Call 之后的代码块会继续执行。
    // 默认 5 秒超时；要"等多久都行"就传 Timeout.Infinite
    public void Call<T>(Request<T> req, Callback<T> callback, Timeout? timeout = null) where T : Response
        => Call(this.Pid, req, callback, timeout);

    // 向目标服务发起一次调用，并等待返回结果
    // 需要配合 await 使用，代码逻辑会在方法调用处阻塞
    // 此方法会阻塞整个服务
    // 如果超时会在调用点抛出 TimeoutException，程序需要自己捕捉并处理
    // 默认 5 秒；要"等多久都行"就传 Timeout.Infinite
    public async Task<T> Request<T>(Request<T> req, Timeout? timeout = null) where T : Response
        => await this.AsyncCall(this.Pid, req, timeout);

    #endregion
}
