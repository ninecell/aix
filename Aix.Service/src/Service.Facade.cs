using System.Reflection;
using Aix.Core;

namespace Aix.Service;

// 提供创建服务和查找服务引用的静态方法。

public partial class Service
{
    // 按服务类声明的种类创建实例并返回引用。
    // 说明：省略 uid 时使用 main，单例只允许使用 main。
    // 注意：创建后还需发送 InitRequest 才会初始化服务。
    public static IServiceReference New<T>(string? uid = null) where T : Service
    {
        var kind = GetKind<T>();
        return New(kind, uid);
    }

    // 按服务种类和实例标识创建服务并返回引用。
    // 说明：省略 uid 时使用 main，单例只允许使用 main。
    // 注意：创建后还需发送 InitRequest 才会初始化服务。
    public static IServiceReference New(string kind, string? uid = null)
    {
        return Factory.New(new ServiceIdentity(kind, uid));
    }

    // 按服务类和实例标识查找引用，未登记时返回 null。
    // 说明：省略 uid 时查找标识为 main 的实例。
    public static IServiceReference? GetReference<T>(string? uid = null) where T : Service
    {
        var kind = GetKind<T>();
        return GetReference(new ServiceIdentity(kind, uid));
    }

    // 按服务身份查找引用，未登记时返回 null。
    public static IServiceReference? GetReference(ServiceIdentity identity)
    {
        return Factory.GetReference(identity);
    }

    // 读取服务类声明的 Kind，缺少服务声明时抛出异常。
    private static string GetKind<T>() where T : Service
    {
        var attr = typeof(T).GetCustomAttribute<ServiceDescriptorAttribute>();
        return attr?.Kind ?? throw new Exception($"Missing service descriptor: {typeof(T)}");
    }
}
