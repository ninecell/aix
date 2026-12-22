using Aix.Conf;
using Aix.Core;
using Proto;
using ActorContext = Proto.IContext;

// aix 框架与 proto.actor 的连接层。
// 每个 `aix service` 在运行层面来看,都是由 `runtime` 来负责消息调度的

namespace Aix.Service.Runtime;

// 注: 不能使用泛型类型 Runtime<T>
// 否则框架层在创建具体 service 的 Runtime 实例时
// 会将业务层的 service class 绑死在框架层的 runtime 实例
// 从而导致 T 被框架层的 ALC 持有, 导致热更后无法释放 T
public partial class ServiceActor : IActor
{
    // 每个服务(Actor)的运行时上下文，被 Runtime 和 Service 实例同时持有
    // runtime 这边的是本体，service 那边的是为了写代码方便的一个引用
    // 在热更时，有一个步骤就是：使用新的 service 实例来替换老的 service 实例
    // 此时需要将 context 设置给新的 service 实例
    private readonly IServiceContext _serviceContext;

    private ServiceRuntime _runtime;
    private IServiceIdentity Identity { get; }

    // 具体服务的实例对象
    // 在热更时,该对象会使用新的程序包中的类的实例, 替换 actor 中旧的实例
    // 因此 service 实例中的状态数据需要用专门的流程进行处理
    // 参见 ServiceBase 中的具体逻辑
    // 热更时要用新实例替换老实例
    private IService _service;

    internal ServiceActor(IServiceIdentity identity, ActorContext ctx)
    {
        Identity = identity;
        var meta = ServiceRegistry.GetDescriptor(identity.Kind);
        if (meta is null) throw new Exception($"service {identity} not found.");

        _serviceContext = new ServiceContext(identity, ctx);
        _runtime = new ServiceRuntime.Create(meta, _serviceContext);

        (_service, _handlers) = SetupService(meta);
        // 重复启动检测：如果检测到相同服务(kind+identity) 则报错
        var old = ServiceFactory.Get();
        if (!old.Pid.Equals(ctx.Self))
            throw new DuplicateServiceException(kind, identity, meta.Class.FullName);
    }


    // context: actor context, 每个 actor 只有一个
    // 处理一条消息时出错: 这条消息到此为止, 服务保留状态、接着处理下一条。
    // 异常不往外抛, 抛出去就交给 proto 的监督策略了
    public async Task ReceiveAsync(ActorContext actorContext)
    {
        // Context.Current 的设置见 Message.Call 里的说明
        Context.Set(_serviceContext);
        try
        {
            // 必须 await:
            // Dispatch 是 async 方法, 它抛的异常都装在返回的 Task 里
            // 直接 return 的话所有的异常，这里一个都接不住
            await Dispatch(actorContext);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _serviceContext.Fail(e);
        }
        finally
        {
            Context.Set(null);
        }
    }

    // 设置当前 runtime 环境
    private (IService, Dictionary<Type, Handler>) SetupService(ServiceDescriptor meta)
    {
        var serviceClass = meta.ClassName;
        var handlers = BuildHandlers(serviceClass);
        var service = (Service)Activator.CreateInstance(serviceClass)!;
        service.Setup(_serviceContext);
        CheckConfig(meta, service);
        return (service, handlers);
    }

    // 检查服务的配置
    private static void CheckConfig(Meta meta, ServiceBase service)
    {
        if (meta.Conf == null) return;

        Configure.TryGet(meta.Conf, out var conf);
        if (conf == null)
        {
            // 输出配置模板，并报错
            var c = (Section)Activator.CreateInstance(meta.Conf)!;
            var template = c.Sample();
            throw new ConfigException(
                $"""
                 Service config not found: {meta.Kind}.
                 Here is the config template:

                 {template}
                 """
            );
        }

        // validate if config
        var ok = (conf as Section)!.Validate(out var messages);
        if (ok) return;

        throw new Exception(
            $"""
             Service config invalid: {meta.Kind}.
             Messages: {string.Join("\n", messages)}
             """
        );
    }
}
