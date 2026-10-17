using Aix.Core.Service;
using Proto;

namespace Aix.Core;

/// <summary>
/// Service facade apis.
/// </summary>
public partial class Services
{
    private static readonly ActorSystem System = new();

    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 若该实例已在运行,直接复用,不会产生第二个实例。
    /// </summary>
    /// <param name="identity">service identity</param>
    /// <typeparam name="T">service class type</typeparam>
    /// <returns>该服务实例的引用。</returns>
    public static async Task<Reference> New<T>(Identity identity, object? args) where T : IService
    {
        var meta = MetaResolver.Resolve(typeof(T));
        var birth = new Birth(meta.Kind, identity, args);

        var props = Props.FromProducer(() => new Service.Runtime(typeof(T), birth));
        var pid = System.Root.Spawn(props);
        return new Reference(meta, identity, pid);
    }


    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 如果是单例，则是固定的 identity，否则由系统生成 identity。
    /// </summary>
    /// <typeparam name="T">Service class</typeparam>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public static Task<Reference> New<T>(object? args) where T : IService
    {
        var meta = MetaResolver.Resolve(typeof(T));
        var id = Identity.Next(meta);
        return New<T>(id);
    }

    public static Reference Ref<T>() where T : IService
    {
        throw new NotImplementedException();
    }
}
