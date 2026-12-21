using Aix.Conf;

namespace Aix.Service;

// service base class
public abstract partial class Service : IService
{
    private static IServiceFactory? _factory;

    private static IServiceFactory Factory => _factory ?? throw new Exception("Service factory is not initialized.");
    public string Kind { get; private set; } = null!;
    public ServiceIdentity Identity { get; private set; } = null!;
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
        Meta.Get(Kind, out var meta);
        if (meta.Conf == null)
        {
            config = null;
            return false;
        }

        if (typeof(T) != meta.Conf)
            throw new Exception(
                $"{Kind}: GetConfig<{typeof(T).Name}>() does not match the declared config type {meta.Conf.Name}");
        Configure.TryGet<T>(out var cfg);
        config = cfg;
        return true;
    }
}
