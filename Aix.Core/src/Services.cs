using Aix.Core.Service;

namespace Aix.Core;

/// <summary>
/// Service facade apis.
/// </summary>
public partial class Services
{
    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 若该实例已在运行,直接复用,不会产生第二个实例。
    /// </summary>
    /// <param name="id">service identity</param>
    /// <typeparam name="T">service class type</typeparam>
    /// <typeparam name="TId">service identity type</typeparam>
    /// <returns>该服务实例的引用。</returns>
    public static async Task<ServiceReference> New<T, TId>(TId id) where T : IService<TId>
    {
        var meta = ServiceMetaResolver.Resolve(typeof(T));
        var identity = ServiceIdentity.ToIdentity(id);
        var pid = await Runtime.ActivateAsync(meta.Kind, identity);

        return new ServiceReference(meta, identity, pid);
    }



    /// <summary>
    /// 启动指定服务的实例并完成自身初始化(init)。
    /// 如果是单例，则是固定的 identity，否则由系统生成 identity。
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public static ServiceReference New<T>() where T : IService<T>
    {
        throw new NotImplementedException();
    }

    public static ServiceReference Ref<T, TId>(TId id) where T : IService<TId>
    {
        throw new NotImplementedException();
    }

    public static ServiceReference Ref<T>() where T : IService<T>
    {
        throw new NotImplementedException();
    }
}
