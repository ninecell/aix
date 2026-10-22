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
public sealed partial class Runtime : IActor
{
    // 具体服务的实例对象
    // 在热更时,该对象会使用新的程序包中的类的实例, 替换 actor 中旧的实例
    // 因此 service 实例中的状态数据需要用专门的流程进行处理
    // 参见 ServiceBase 中的具体逻辑
    [Reloadaware(Tips = "热更时要用新实例替换老实例")] private ServiceBase Service;

    // runtime context
    private readonly Context _context;

    internal Runtime(string kind, Identity identity, ActorContext ctx)
    {
        if (!Meta.Get(kind, out var meta)) throw new Exception($"Service meta not found for {kind}");
        Service = (ServiceBase)Activator.CreateInstance(meta.Type)!;
        Service.Logger = Logging.Create($"{kind}:{identity}");
        Service.ActorContext = ctx;
        _context = new Context(kind, identity, ctx);
    }

    // context: actor context, 每个 actor 只有一个
    public Task ReceiveAsync(ActorContext context)
    {
        // Context.Current 的设置见 Message.Call 里的说明
        Context.Set(_context);


        // 生命周期消息先接住不做事：Started/Stopping/Stopped 的分发(调 [Init]/[Stop] 钩子)
        // 还没实现。不接住的话，实例一出生就会因 NotImplementedException 被监督策略反复重启。
        if (context.Message is Started or Stopping or Stopped or Restarting) return Task.CompletedTask;

        // 业务消息：分派给 handler 表处理(handler 表还没建)
        throw new NotImplementedException();
    }
}
