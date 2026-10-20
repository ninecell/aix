using Aix.Core.Service;
using Aix.Core.Runtime;
using Aix.Logging;
using Proto;

namespace Aix.Core;

/// <summary>
/// Service facade apis.
/// </summary>
public static class Services
{
    private static readonly ActorSystem System = new();

    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 若该实例已在运行,直接复用,不会产生第二个实例。
    /// </summary>
    /// <param name="identity">service identity</param>
    /// <param name="args">启动参数</param>
    /// <typeparam name="T">service class type</typeparam>
    /// <returns>该服务实例的引用。</returns>
    public static async Task<Reference> New<T>(Identity identity, object? args) where T : ServiceBase
    {
        var type = typeof(T);
        var meta = Meta.Resolve(type);
        var kind = meta.Kind;

        // 如果要重启服务,走 restart 接口
        if (Reference.Exists(kind, identity))
        {
            var cname = typeof(T).FullName;
            throw new InvalidDataException($"Service already exists: {kind}<{identity}>, class: {cname}");
        }

        var props = Props.FromProducer(() => new Runtime.Runtime(type, kind, identity));
        var pid = System.Root.Spawn(props);
        var reference = new Reference(kind, identity, pid);
        // add to registry
        Reference.Add(reference);

        // TODO 发送 Init 命令,让服务完成自身初始化
        return reference;
    }


    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 如果是单例，则是固定的 identity，否则由系统生成 identity。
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

    public static Reference Get<T>() where T : ServiceBase
    {
        throw new NotImplementedException();
    }
}
