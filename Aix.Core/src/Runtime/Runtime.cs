using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Logging;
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
    private readonly Context _context;

    // 具体服务的实例对象
    // 在热更时,该对象会使用新的程序包中的类的实例, 替换 actor 中旧的实例
    // 因此 service 实例中的状态数据需要用专门的流程进行处理
    // 参见 ServiceBase 中的具体逻辑
    [Reloadaware(Tips = "热更时要用新实例替换老实例")] private readonly ServiceBase Service;


    internal Runtime(string kind, Identity identity, ActorContext ctx)
    {
        if (!Meta.Get(kind, out var meta)) throw new Exception($"Service meta not found for {kind}");
        Service = (ServiceBase)Activator.CreateInstance(meta.Type)!;
        // logger 的名字决定怎么给这个服务调级别: [logging.level] 配置和 Logger.SetLevel 都是从名字开头起,
        // 按点号一段一段往短了匹配(配 Game.Room 就管得到 Game.Room.room-5)。
        // 所以服务种类(kind)必须放在名字最前面, 实例相关的部分(identity、以后要加的 PID 等)用点号接在后面;
        // 要是把 PID 放在最前面(如 $123.Game.Room), 按种类配的级别就全都匹配不上了。
        // 现在用的冒号也有这个问题: Game.Room:room-5 除了写全名能命中, 只会按 Game 匹配, 配 Game.Room 管不到它
        Service.Logger = Logger.Create($"{kind}:{identity}");
        Service.ActorContext = ctx;
        _context = new Context(kind, identity, ctx);
    }

    // context: actor context, 每个 actor 只有一个
    public Task ReceiveAsync(ActorContext context)
    {
        // Context.Current 的设置见 Message.Call 里的说明
        Context.Set(_context);
        Service.Logger.Debug("message received");
        try
        {
            return Dispatch(context);
        }
        catch (Exception e)
        {
        }

        return Task.CompletedTask;
    }
}
