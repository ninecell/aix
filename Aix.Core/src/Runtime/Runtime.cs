using Proto;
using MessageContext = Proto.IContext;

namespace Aix.Core.Runtime;

/// <summary>
/// aix 框架与 proto.actor 的连接层。
/// 每个 `aix service` 在运行层面来看,都是由 `runtime` 来负责消息调度的
/// </summary>
public sealed partial class Runtime<T> : IActor
{
    private Context _context;
    // target service class meta.
    private Type _type;

    internal Runtime(Context context)
    {
        _context = context;
        _type = typeof(T);
    }

    public Task ReceiveAsync(MessageContext context)
    {
        // 生命周期消息先接住不做事：Started/Stopping/Stopped 的分发(调 [Init]/[Stop] 钩子)
        // 还没实现。不接住的话，实例一出生就会因 NotImplementedException 被监督策略反复重启。
        if (context.Message is Started or Stopping or Stopped or Restarting)
        {
            return Task.CompletedTask;
        }

        // 业务消息：分派给 handler 表处理(handler 表还没建)
        throw new NotImplementedException();
    }
}
