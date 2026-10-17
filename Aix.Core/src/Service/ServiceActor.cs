using Proto;

namespace Aix.Core.Service;

/// <summary>
/// Service actor
/// aix 框架与 proto.actor 的连接层。
/// 每个 <see cref="IService{TId}"/> 在运行时都是一个 proto.actor 实例。
/// </summary>
internal sealed class ServiceActor(ServiceMeta meta) : IActor
{
    private ServiceMeta _meta = meta;

    /// <summary>
    /// 造出注册一个 kind 用的 Props，启动装配时每个 kind 调用一次、和 kind 一起注册进 cluster。
    /// 之后 cluster 每次激活该 kind 的一个 (kind, identity) 实例，都会执行 producer 造一个新的
    /// ServiceActor——100 个玩家就是 100 个 ServiceActor，共享同一份 meta 和 T 上的静态 handler。
    /// </summary>
    /// <param name="meta">该 kind 的服务元数据。</param>
    internal static Props CreateProps(ServiceMeta meta)
        => Props.FromProducer(() => new ServiceActor(meta));

    public Task ReceiveAsync(IContext context)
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
