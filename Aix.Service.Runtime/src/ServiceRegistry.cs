using System.Collections.Concurrent;

namespace Aix.Service.Runtime;

internal static class ServiceRegistry
{
    private static IReadOnlyDictionary<string, ServiceDescriptor> Descriptors { get; set; } =
        new Dictionary<string, ServiceDescriptor>();

    // 已经创建的服务实例
    private static readonly ConcurrentDictionary<(string, ServiceIdentity), ServiceReference> References = new();

    internal static ServiceDescriptor? GetDescriptor(string kind)
    {
        return Descriptors.GetValueOrDefault(kind);
    }

    internal static void RegisterDescriptors(IDictionary<string, ServiceDescriptor> descriptors)
    {
        // 调用方还要用发现结果做编排。依赖数组也要复制，不能从外面改动已发布的声明。
        Descriptors = descriptors.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Depends = [.. pair.Value.Depends] });
    }
}
