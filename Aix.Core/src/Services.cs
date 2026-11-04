using System.Reflection;
using Aix.Core.Service;
using Proto;

namespace Aix.Core;

public static class Services
{
    // 同一个进程中，不同的 ActorSystem 实例间的消息，会被投递到不同通道
    // 所以除非明确需要不同的通道，否则应该使用同一个 actorSystem 实例
    // 如果需要跨节点互通，需要： .WithRemote(config)
    // 并: system.Remote().StartAsync()
    // 并在停服时 system.Remote.ShutdownAsync()
    internal static readonly ActorSystem System = new();

    // 启动指定服务的实例并完成自身初始化(init)。
    // 同一个实例(同 kind、同 identity)已经存在时直接抛异常, 两个线程同时 New 同一个实例也只有一个能成功;
    // 要重启走 restart 接口(待建)。
    // 注意: args 会被框架长期持有, restart 时要用同样的参数重新启动服务
    // 所以 args 的对象图里不能出现业务模块里的类型(业务对象/装业务对象的容器/绑业务方法的委托)
    // 框架攥着它, 它就带着旧 ALC 里的类型一直活着, 热更后旧 ALC 永远卸不掉
    // 基本类型和 string 天然安全; 判据只有一条——类型定义在哪个 ALC(List<string> 没事, List<业务DTO> 有事)
    public static Task<Reference> New<T>(Identity identity, object? args = null) where T : ServiceBase
    {
        // 起服务只认登记表: 表里没有 = 还没 Discover, 在门口报清楚,
        // 好过 spawn 进 Runtime 深处才炸(Runtime ctor 查的是同一张表)
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"Service not registered: {typeof(T).FullName}, run Discover first");

        return Spawn(meta.Kind, identity, args, typeof(T).FullName);
    }


    // 启动指定服务的实例并完成自身初始化(init)。
    // 如果是单例，则是固定的 identity，否则由系统生成 identity。
    // args 的注意事项见上面的重载: 框架长期持有, 对象图里不能有业务模块的类型
    public static Task<Reference> New<T>(object? args = null) where T : ServiceBase
    {
        if (!Meta.Get<T>(out var meta))
            throw new Exception($"Service not registered: {typeof(T).FullName}, run Discover first");

        return New<T>(Identity.Next(meta), args);
    }

    // 按 kind 起服务:编排清单(orchestration)里只有 kind 字符串,框架侧拿不到类型。
    // 如果是单例，则是固定的 identity，否则由系统生成 identity。
    // args 的注意事项见上面的重载: 框架长期持有, 对象图里不能有业务模块的类型
    public static Task<Reference> New(string kind, object? args = null)
    {
        if (!Meta.Get(kind, out var meta))
            throw new Exception($"Service not registered: {kind}, run Discover first");

        return Spawn(kind, Identity.Next(meta), args, null);
    }

    // spawn 核心:三处 New 的公共路径
    private static async Task<Reference> Spawn(string kind, Identity identity, object? args, string? className)
    {
        // 如果要重启服务,走 restart 接口
        if (Reference.Exists(kind, identity)) throw AlreadyExists(kind, identity, className);

        var props = Props.Empty.WithProducer((system, ctx) =>
            // 如果把 meta 传到闭包，会导致 meta 被闭包持有
            // 而 meta 里面有 Type 字段，从而就会导致 旧的 type 被闭包持有
            // 阻塞热更，导致旧的ALC无法释放
            // 所以这里只传基本数据：kind, identity 等
            new Runtime.Runtime(kind, identity, ctx)
        );
        var pid = System.Root.Spawn(props);

        // 上面的查重和这里的登记分成了两步: 两个线程同时 New 同一个实例时, 两边都能通过查重、各起一个 actor。
        // 登记本身是一步完成的, 只有一边能登记成功; 登记失败的一边把自己刚起的 actor 停掉, 再报"已存在"。
        // 注意: 被停掉的那个已经造出了服务对象(构造函数跑过), 停的时候还会收到 Started/Stopping/Stopped。
        // 以后 Runtime 接上生命周期时, 不能让这种没 New 成功的实例跑服务的 Init/Stop(比如加载数据、存盘),
        // 否则输掉的这一份会去初始化、甚至用空数据覆盖赢的那一份存的盘
        var reference = new Reference(kind, identity, pid);
        if (!Reference.TryAdd(reference))
        {
            await System.Root.StopAsync(pid);
            throw AlreadyExists(kind, identity, className);
        }

        // TODO 发送 Init 命令,让服务完成自身初始化
        return reference;
    }

    private static Exception AlreadyExists(string kind, Identity identity, string? className)
    {
        var which = className is null ? "" : $", class: {className}";
        return new Exception($"Service already exists: {kind}<{identity}>{which}");
    }

    // 从程序集中扫描发现 service 信息
    public static IReadOnlyDictionary<string, Meta> Discover(List<Assembly> assemblies)
    {
        foreach (var type in assemblies.SelectMany(SafeGetTypes))
        {
            // skip no [Service] type
            if (type.GetCustomAttribute<ServiceAttribute>(false) is null) continue;
            CheckShape(type);
            var meta = Meta.Resolve(type);
            Meta.Add(meta);
        }

        return Meta.Metas;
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
