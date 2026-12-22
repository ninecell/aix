using Aix.Core;

namespace Aix.Service.Runtime;

internal static class ServiceRegistry
{
    private static readonly Lock Gate = new();

    // 已经创建的服务实例
    private static readonly Dictionary<IServiceIdentity, ServiceReference> References = new();

    private static Dictionary<string, ServiceDescriptor> Descriptors { get; set; } = new();

    internal static ServiceDescriptor? GetDescriptor(string kind)
    {
        return Descriptors.GetValueOrDefault(kind);
    }

    // 注册本进程启动时发现的所有 ServiceDescriptor 实例
    internal static void RegisterDescriptors(IDictionary<string, ServiceDescriptor> descriptors)
    {
        // 调用方还要用发现结果做编排。依赖数组也要复制，不能从外面改动已发布的声明。
        Descriptors = descriptors.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Depends = [.. pair.Value.Depends] });
    }

    // 检查一个服务是否存在
    internal static bool Exists(IServiceIdentity identity)
    {
        var meta = GetDescriptor(identity.Kind);
        if (meta == null) throw new Exception($"service descriptor not found: {identity}");

        var reference = TryGetReference(identity);
        return reference != null;
    }

    internal static ServiceReference? TryGetReference(IServiceIdentity identity)
    {
        lock (Gate)
        {
            var ok = References.TryGetValue(identity, out var reference);
            return !ok ? null : reference;
        }
    }

    internal static ServiceReference Get(IServiceIdentity identity)
    {
        var r = TryGetReference(identity);
        return r ?? throw new Exception($"service descriptor not found: {identity}");
    }
}
