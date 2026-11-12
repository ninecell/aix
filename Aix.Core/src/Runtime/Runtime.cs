using Aix.Core.Reloading;
using Aix.Core.Service;
using Proto;
using ActorContext = Proto.IContext;

// aix 框架与 proto.actor 的连接层。
// 每个 `aix service` 在运行层面来看,都是由 `runtime` 来负责消息调度的

namespace Aix.Core.Runtime;

// 注: 不能使用泛型类型 Runtime<T>
// 否则框架层在创建具体 service 的 Runtime 实例时
// 会将业务层的 service class 绑死在框架层的 runtime 实例
// 从而导致 T 被框架层的 ALC 持有, 导致热更后无法释放 T
public partial class Runtime : IActor
{
    // 每个服务(Actor)的运行时上下文，被 Runtime 和 Service 实例同时持有
    // runtime 这边的是本体，service 那边的是为了写代码方便的一个引用
    // 在热更时，有一个步骤就是：使用新的 service 实例来替换老的 service 实例
    // 此时需要将 context 设置给新的 service 实例
    private readonly Context _context;

    // 具体服务的实例对象
    // 在热更时,该对象会使用新的程序包中的类的实例, 替换 actor 中旧的实例
    // 因此 service 实例中的状态数据需要用专门的流程进行处理
    // 参见 ServiceBase 中的具体逻辑
    [Reloadaware(Tips = "热更时要用新实例替换老实例")] private ServiceBase _service;


    internal Runtime(string kind, Identity identity, ActorContext ctx)
    {
        if (!Meta.Get(kind, out var meta))
            throw new Exception($"Service meta not found for {kind}");
        Kind = kind;
        Identity = identity;

        _service = (ServiceBase)Activator.CreateInstance(meta.Class)!;
        _context = new Context(kind, identity, ctx);
        _service.Setup(_context);

        // 重复启动检测：如果检测到相同服务(kind+identity) 则报错
        var winner = Reference.GetOrAdd(kind, identity, ctx.Self);
        if (!winner.Pid.Equals(ctx.Self))
            throw new DuplicateServiceException(kind, identity, meta.Class.FullName);
    }

    private string Kind { get; }
    private Identity Identity { get; }

    // context: actor context, 每个 actor 只有一个
    // 处理一条消息时出错: 这条消息到此为止, 服务保留状态、接着处理下一条。
    // 异常不往外抛, 抛出去就交给 proto 的监督策略了
    public async Task ReceiveAsync(ActorContext actorContext)
    {
        // Context.Current 的设置见 Message.Call 里的说明
        Context.Set(_context);
        try
        {
            // 必须 await:
            // Dispatch 是 async 方法, 它抛的异常都装在返回的 Task 里
            // 直接 return 的话所有的异常，这里一个都接不住
            await Dispatch(actorContext);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _context.Fail(e);
        }
        finally
        {
            Context.Set(null);
        }
    }
}
