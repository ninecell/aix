using Aix.Core;
using Proto;
using MailboxProducer = Aix.Core.Mailbox.MailboxProducer;

namespace Aix.Service.Runtime;

// 在指定的 Actor 系统中创建服务实例，并提供按身份查找引用的入口。
internal sealed class ServiceFactory(ActorSystem actorSystem) : IServiceFactory
{
    // 创建使用独立 Actor 系统的服务工厂。
    internal ServiceFactory() : this(new ActorSystem()) { }

    // 校验服务种类和身份，创建实例并返回引用。
    // 说明：实例创建成功不代表服务已经初始化。
    public IServiceReference New(IServiceIdentity identity)
    {
        var descriptor = ServiceRegistry.GetDescriptor(identity.Kind)
                         ?? throw new Exception($"Service not registered: {identity}");
        ServiceRegistry.CheckIdentity(identity, descriptor);
        return Spawn(identity);
    }

    // 查找已登记的实例引用，不存在时返回 null。
    public IServiceReference? GetReference(IServiceIdentity identity)
    {
        return ServiceRegistry.TryGetReference(identity);
    }

    // 为新实例创建 Actor 和邮箱，并核对登记的引用是否指向本次创建的 Actor。
    private IServiceReference Spawn(IServiceIdentity identity)
    {
        if (ServiceRegistry.Exists(identity))
            throw new Exception($"Service already exists: {identity}");

        // 创建函数只保留服务身份，重启时才能读取最新定义，也不会长期引用旧业务类型。
        var props = Props.Empty
            .WithProducer((_, ctx) => new ServiceActor(identity, ctx))
            .WithMailbox(MailboxProducer.Create);

        var pid = actorSystem.Root.Spawn(props);
        var reference = ServiceRegistry.Get(identity);
        if (reference is null || !pid.Equals(reference.Pid))
            throw new Exception($"Failed to spawn service: {identity}");
        return reference;
    }
}
