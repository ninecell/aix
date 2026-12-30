using System.Reflection;
using Aix.Conf;
using Aix.Core;

namespace Aix.Service;

// 为服务提供身份、运行上下文、配置访问和生命周期方法。
// 说明：每种业务请求由一个公共实例方法处理，唯一参数的类型须与请求的实际类型一致。
// 注意：请求声明了响应类型 T 时，处理方法须返回 Task<T>，否则须返回 Task。
// 说明：同一服务按邮箱取出的顺序逐条处理请求。热更新替换服务对象，保留原有地址和邮箱。
public abstract partial class Service : IService
{
    // 所有服务共用的实例工厂。
    private static IServiceFactory? _factory;

    // 取得已设置的服务工厂，尚未设置时抛出异常。
    private static IServiceFactory Factory => _factory ?? throw new Exception("Service factory is not initialized.");
    // 当前实例的身份，由 Setup 在构造或迁移完成后设置。
    public IServiceIdentity Identity { get; private set; } = null!;
    // 当前实例的运行上下文，由 Setup 设置，构造期间尚不可用。
    public IServiceContext Context { get; private set; } = null!;

    // 设置用于创建和查找服务的工厂，只允许设置一次。
    internal static void SetFactory(IServiceFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (Interlocked.CompareExchange(ref _factory, factory, null) is not null)
            throw new Exception("Service factory is already initialized.");
    }

    // 从 main 配置空间读取服务声明的配置节。
    // 说明：返回值表示是否声明了配置类型。返回 true 但 config 为 null，表示找不到对应配置。
    // 注意：T 必须与声明的配置类型完全一致。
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
