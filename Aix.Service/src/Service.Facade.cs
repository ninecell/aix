using System.Reflection;
using Aix.Annos;

namespace Aix.Service;

// service factory/facade

public partial class Service
{
    // 创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static IServiceReference New<T>(ServiceIdentity? identity = null) where T : Service
    {
        var kind = GetKind<T>();
        return Factory.New(kind, identity);
    }

    // 根据服务类型，创建一个新的服务实例(actor)。
    // 注意，所有需要调用 await Reference.Init() 才能完成服务自身初始化
    public static IServiceReference New(string kind, ServiceIdentity? identity = null)
    {
        return Factory.New(kind, identity);
    }


    // 读取服务声明中的 kind
    private static string GetKind<T>() where T : Service
    {
        var attr = typeof(T).GetCustomAttribute<ServiceDescriptorAttribute>();
        return attr?.Kind ?? throw new Exception($"Missing service descriptor: {typeof(T)}");
    }
}
