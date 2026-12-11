using System.Reflection;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Proto;
using Proto.Mailbox;

namespace Aix.Core;

public static class Services
{
    // 同一个进程中，不同的 ActorSystem 实例间的消息，会被投递到不同通道
    // 所以除非明确需要不同的通道，否则应该使用同一个 actorSystem 实例
    // 如果需要跨节点互通，需要： .WithRemote(config)
    // 并: system.Remote().StartAsync()
    // 并在停服时 system.Remote.ShutdownAsync()
    internal static readonly ActorSystem System = new();

    // 创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static Reference New<T>(Identity identity) where T : ServiceBase
    {
        // 起服务只认登记表: 表里没有 = 还没 Discover, 在门口报清楚,
        // 好过 spawn 进 Runtime 深处才炸(Runtime ctor 查的是同一张表)
        return !Meta.Get<T>(out var meta)
            ? throw new Exception($"Service not registered: {typeof(T).FullName}")
            : Spawn(meta.Kind, identity, typeof(T).FullName!);
    }

    // 创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static Reference New<T>() where T : ServiceBase
    {
        return !Meta.Get<T>(out var meta)
            ? throw new Exception($"Service not registered: {typeof(T).FullName}")
            : New<T>(Identity.Next(meta));
    }

    // 根据服务类型，创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static Reference New(string kind)
    {
        var ok = Meta.Get(kind, out var meta);
        if (!ok) throw new Exception($"Service not registered: {kind}");
        var classname = meta.Class.FullName!;
        return Spawn(kind, Identity.Next(meta), classname);
    }

    // spawn 核心:三处 New 的公共路径
    private static Reference Spawn(string kind, Identity identity, string className)
    {
        // 如果要重启服务,走 restart 接口
        if (Reference.Exists(kind, identity)) throw new DuplicateServiceException(kind, identity, className);

        var props = Props.Empty.WithProducer((system, ctx) =>
            // 如果把 meta 传到闭包，会导致 meta 被闭包持有
            // 而 meta 里面有 Type 字段，从而就会导致 旧的 type 被闭包持有
            // 阻塞热更，导致旧的ALC无法释放
            // 所以这里只传基本数据：kind, identity 等
            new Runtime.Runtime(kind, identity, ctx)
        )
        // 邮箱沿用 proto 的默认邮箱，只把装业务消息的队列换成带优先的那条; 系统消息的队列照 proto 普通邮箱的配法。
        // 每个服务各建一份队列，工厂和队列都不记业务的 Type
        .WithMailbox(() => new DefaultMailbox(new LockingUnboundedMailboxQueue(4), new PriorityMailboxQueue()));
        var pid = System.Root.Spawn(props);

        // 登记发生在 Runtime 构造期(Spawn 返回前), 这里只核对登记上的是不是自己
        var reference = Reference.Get(kind, identity)!;
        return pid.Equals(reference.Pid)
            ? reference
            : throw new DuplicateServiceException(kind, identity, className);
    }

    // 从程序集中扫描发现 service 信息
    public static IReadOnlyDictionary<string, Meta> Discover(List<Assembly> assemblies)
    {
        var metas = new Dictionary<string, Meta>();
        foreach (var type in assemblies.SelectMany(SafeGetTypes))
        {
            // skip no [Service] type
            if (type.GetCustomAttribute<ServiceAttribute>(false) is null) continue;
            CheckShape(type);
            var meta = Meta.Resolve(type);
            metas[meta.Kind] = meta;
        }

        return metas;
    }


    // GetTypes 会强制解析程序集里每个类型, 清单漏配了依赖就在这里炸
    // (比服务跑到一半才炸好), 包一层给人看得懂的错
    private static Type[] SafeGetTypes(Assembly asm)
    {
        try
        {
            return asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            throw new Exception($"failed to load types in '{asm.FullName}', missing dependencies?", e);
        }
    }

    // 挂了 [Service] 但形状不对的, 现在报清楚, 好过 spawn 时死得不明不白
    // Runtime 用 Activator.CreateInstance(type) 造实例: 只认具体的类, 而且要有 public 无参构造
    // internal: 测试直接调它
    internal static void CheckShape(Type type)
    {
        if (!typeof(ServiceBase).IsAssignableFrom(type))
            throw new Exception($"[Service] on non-service type: {type.FullName}, must derive ServiceBase");
        if (type.IsAbstract)
            throw new Exception($"service type is abstract: {type.FullName}");
        if (type.ContainsGenericParameters)
            throw new Exception($"service type is generic: {type.FullName}, must be a concrete class");
        if (type.GetConstructor(Type.EmptyTypes) is null)
            throw new Exception($"service type has no public parameterless constructor: {type.FullName}");
    }
}
