using Aix.Core.Service;
using Proto;

namespace Aix.Core;

/// <summary>
///     Service facade apis.
/// </summary>
public static class Services
{
    // 同一个进程中，不同的 ActorSystem 实例间的消息，会被投递到不同通道
    // 所以除非明确需要不同的通道，否则应该使用同一个 actorSystem 实例
    // 如果需要跨节点互通，需要： .WithRemote(config)
    // 并: system.Remote().StartAsync()
    // 并在停服时 system.Remote.ShutdownAsync()
    internal static readonly ActorSystem System = new();

    /// <summary>
    ///     启动指定服务的实例并完成自身初始化(init)。
    ///     若该实例已在运行,直接复用,不会产生第二个实例。
    /// </summary>
    /// <param name="identity">service identity</param>
    /// <param name="args">启动参数</param>
    /// <typeparam name="T">service class type</typeparam>
    /// <returns>该服务实例的引用。</returns>
    public static async Task<Reference> New<T>(Identity identity, object? args) where T : ServiceBase
    {
        var meta = Meta.Resolve<T>();
        var kind = meta.Kind;

        // 如果要重启服务,走 restart 接口
        if (Reference.Exists(kind, identity))
        {
            var cname = typeof(T).FullName;
            throw new Exception($"Service already exists: {kind}<{identity}>, class: {cname}");
        }

        var props = Props.Empty.WithProducer((system, ctx) =>
            new Runtime.Runtime(kind, identity, ctx)
        );
        var pid = System.Root.Spawn(props);
        var reference = new Reference(kind, identity, pid);
        // add to registry
        Reference.Add(reference);

        // TODO 发送 Init 命令,让服务完成自身初始化
        return reference;
    }


    /// <summary>
    ///     启动指定服务的实例并完成自身初始化(init)。
    ///     如果是单例，则是固定的 identity，否则由系统生成 identity。
    /// </summary>
    /// <typeparam name="T">Service class</typeparam>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public static Task<Reference> New<T>(object? args) where T : ServiceBase
    {
        var meta = Meta.Resolve(typeof(T));
        var id = Identity.Next(meta);
        return New<T>(id, args);
    }
}
