using System.Collections.Concurrent;
using Aix.Core.Messaging;
using Aix.Core.Reloading;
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

    // 本服务是否参与热更: 只看类所在程序集位于哪一侧, 没有按服务关闭热更的开关。
    // 类装在可回收加载上下文里(业务程序集)才会换版; 框架侧的类在默认加载上下文里, 没有新版本可换。
    // 不留按服务豁免的口子: 那样的服务只要引用了业务程序集, 旧版本就永远卸不掉
    public bool Reloadable
    {
        get
        {
            return Meta.Get(Kind, out var meta) && Transfer.IsHot(meta.Class);
        }
    }

    #endregion

    #region static api methods

    // 获取所有服务 Ref
    public static IReadOnlyList<Reference> All() => Cache.Values.ToList();

    public static bool Exists(string kind, Identity identity) => Cache.TryGetValue((kind, identity), out _);

    public static Reference? Get(string kind, Identity identity)
    {
        return Cache.TryGetValue((kind, identity), out var reference) ? reference : null;
    }

    // 根据服务类型获取实例，仅单例服务可用，找到多个实例，则报错
    public static Reference? Get<T>() where T : ServiceBase
    {
        var type = typeof(T);
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"No service metadata found for {type.Name}");

        return Cache.Values.SingleOrDefault(r => r.Kind == meta.Kind);
    }

    // 根据服务类型 + id 获取实例
    public static Reference? Get<T>(Identity identity) where T : ServiceBase
    {
        var type = typeof(T);
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"No service metadata found for {type.Name}");

        if (!Cache.TryGetValue((meta.Kind, identity), out var reference))
            throw new Exception($"No service reference found for {type.Name}");
        return reference;
    }

    // 根据条件查找服务的实例
    // 用法举例:
    // Reference.Find<Room>(r => r.Reloadable && r.Identity != id);
    public static List<Reference> Find<T>(Func<Reference, bool>? match = null)
        where T : ServiceBase
    {
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"No service metadata found for {typeof(T).Name}");

        return [ .. Cache.Values.Where(r =>
                r.Kind == meta.Kind && (match == null || match(r)))
        ];
    }


    internal static Reference GetOrAdd(string kind, Identity identity, PID pid)
        => Cache.GetOrAdd((kind, identity), _ => new(kind, identity, pid));

    // 移除一个引用; 只有在服务停止之后才能被调用
    internal static void Remove(string kind, Identity id, PID pid)
    {
        if(Cache.TryGetValue((kind, id), out var r) && r.Pid == pid)
            Cache.Remove((kind, id), out _);
    }

    #endregion

    #region lifecycle methods

    // 调用服务自身的初始化方法(串行)
    public async Task<InitResponse> Init(params object?[] args)
    {
        return await Request<InitResponse>(new InitRequest {Args = args});
    }

    // 停止服务，串行
    public async Task<StopResponse> Stop(string reason,TimeSpan? timeout = null)
    {
        return await Request<StopResponse>(new StopRequest { Reason = reason }, timeout);
    }

    #endregion


    #region message api methods

    // 发送一条消息到目标服务，不等待返回结果
    public void Send(Request req) => Send(this.Pid, req);


    // 对目标服务发起调用，回信到了在回调里处理；只能在服务里调用(服务外用 Request)
    // 不会卡住当前服务：Call 马上返回，等回信期间本服务照常处理别的消息
    // 没拿到结果(对方处理时出错、超时(默认 5 秒)、对方不存在)时回调照样会执行，拿到的 Task 带着 CallException；
    //   回调里不接的话，异常由框架记日志，并给当前这条消息的请求方回错误
    // 注意!!! 传 Timeout.InfiniteTimeSpan = 回信不来就一直等：对方一直不回信(比如对方的处理方法没有返回结果)，
    //   回调永远不会执行，也没有任何报错。只给 boot 这类本来就要等很久的地方用
    public void Call<T>(Request<T> req, Callback<T> callback, TimeSpan? timeout = null) where T : Response
        => Call(this.Pid, req, callback, timeout);

    // 向目标服务发起一次调用，用 await 等它的回信
    // 注意!!! 在服务里调用时，从发出请求到收到回信(或超时)这段时间，本服务不会处理任何别的消息，
    //   新来的消息只能在邮箱里排队；想边等回信边处理别的消息，用 Call
    // 没拿到结果(对方处理时出错、超时(默认 5 秒)、对方不存在)时，在 await 处抛 CallException：
    //   不接的话，当前这条消息到此为止，服务接着处理下一条；只有想降级时才 catch 它
    // 注意!!! 传 Timeout.InfiniteTimeSpan = 回信不来就一直等：对方一直不回信(比如对方的处理方法没有返回结果)，
    //   本服务就再也不处理别的消息，而且没有任何报错，很难查出原因。
    public async Task<T> Request<T>(Request<T> req, TimeSpan? timeout = null) where T : Response
        => await this.Request(this.Pid, req, timeout);

    #endregion

    public override string ToString()
    {
        return $"{Kind}.{Identity}";
    }
}
