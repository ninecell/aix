using System.Reflection;
using Aix.Conf;
using Aix.Core;

namespace Aix.Service;

// service base class
public abstract partial class Service : IService
{
    private static IServiceFactory? _factory;

    private static IServiceFactory Factory => _factory ?? throw new Exception("Service factory is not initialized.");
    public IServiceIdentity Identity { get; private set; } = null!;
    public IServiceContext Context { get; private set; } = null!;

    internal static void SetFactory(IServiceFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (Interlocked.CompareExchange(ref _factory, factory, null) is not null)
            throw new Exception("Service factory is already initialized.");
    }

    // 获取本服务的配置对象(如果需要配置的话)
    // 返回值: bool 服务是否需要配置
    // config: 实际的配置对象，可能为空
    // 当 bool = true, config = null 则表示需要配置但没配
    protected bool GetConfig<T>(out T? config) where T : Section, new()
    {
        var declared = GetType().GetCustomAttribute<ServiceDescriptorAttribute>()?.Conf;
        if (declared is null)
        {
            config = null;
            return false;
        }

        if (typeof(T) != declared)
            throw new Exception(
                $"{Identity.Kind}: GetConfig<{typeof(T).Name}>() does not match the declared config type {declared.Name}");
        Config.Space("main").TryGet<T>(out config);
        return true;
    }
}
