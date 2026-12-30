using Aix.Core;

namespace Aix.Hosting.Orchestration;

// 管理节点编排中要启动的服务。
// 说明：可以按类型添加服务，也可以直接给出一个或多个服务名称。
// 注意：编排结束时清单不能为空，同一服务不能重复列出。启动前会自动补齐依赖的单例服务。
public sealed class ServiceList
{
    private readonly List<ServiceEntry> _entries = [];

    // 按服务类型添加条目，可指定依赖或启动权重以替换声明值。
    // 说明：只从 ServiceDescriptor 特性读取服务名称，清单不保留类型引用。
    public void Add<T>(string[]? depends = null, long? weight = null)
    {
        var attr = typeof(T).GetCustomAttributesData().SingleOrDefault(a => a.AttributeType == typeof(ServiceDescriptorAttribute));
        if (attr?.ConstructorArguments[0].Value is not string kind)
            throw new Exception($"Type '{typeof(T).FullName}' is not a service: missing service descriptor");
        Add(kind, depends, weight);
    }

    // 一次添加多个服务条目，也可以直接传入多个服务名称。
    // 注意：传入的条目数组为 null 时抛出 ArgumentNullException。
    public void Add(params ServiceEntry[] items)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));
        foreach (var item in items) _entries.Add(item);
    }

    // 按名称添加一个服务，可指定依赖或启动权重以替换声明值。
    public void Add(string kind, string[]? depends = null, long? weight = null)
    {
        _entries.Add(new ServiceEntry(kind) { Depends = depends, Weight = weight });
    }

    // 移除指定名称的所有服务条目，找不到时抛出异常。
    // 注意：如果其他服务仍依赖它，生成启动清单时还会把它补回。
    public void Remove(string kind)
    {
        if (_entries.RemoveAll(entry => entry.Kind == kind) == 0)
            throw new Exception($"cannot remove '{kind}': not in the list");
    }

    // 按添加顺序排列的只读服务清单。
    public IReadOnlyList<ServiceEntry> Entries => _entries;
}
