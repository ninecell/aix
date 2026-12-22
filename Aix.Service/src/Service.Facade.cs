using System.Reflection;
using Aix.Core;

namespace Aix.Service;

// service factory/facade

public partial class Service
{
    // 创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static IServiceReference New<T>(string? uid = null) where T : Service
    {
        var kind = GetKind<T>();
        return New(kind, uid);
    }

    // 根据服务类型，创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static IServiceReference New(string kind, string? uid = null)
    {
        return Factory.New(new ServiceIdentity(kind, uid));
    }

    public static IServiceReference? GetReference<T>(string? uid = null) where T : Service
    {
        var kind = GetKind<T>();
        return GetReference(new ServiceIdentity(kind, uid));
    }

    // 获取服务实例引用对象
    public static IServiceReference? GetReference(ServiceIdentity identity)
    {
        return Factory.GetReference(identity);
    }

    // 读取服务声明中的 kind
    private static string GetKind<T>() where T : Service
    {
        var attr = typeof(T).GetCustomAttribute<ServiceDescriptorAttribute>();
        return attr?.Kind ?? throw new Exception($"Missing service descriptor: {typeof(T)}");
    }
}
