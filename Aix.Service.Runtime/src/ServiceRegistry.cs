using Aix.Alc;
using Aix.Core;

namespace Aix.Service.Runtime;

// 将同一版本的服务描述和程序集加载计划保存在一起。
// 说明：创建和重启服务时需要同时取得两者，避免使用不同版本的内容。
internal sealed record ServiceDefinition(ServiceDescriptor Descriptor, AssemblyPlan Plan);

// 管理已发布的服务定义和已创建的实例引用。
internal static partial class ServiceRegistry
{
    // 协调定义发布、实例登记和版本切换，避免登记过期实例。
    private static readonly Lock Gate = new();
    // 按服务种类和实例标识保存已登记的引用。
    private static readonly Dictionary<(string Kind, string Uid), ServiceReference> References = new();
    // 供创建和重启服务时查询的定义表，更新时整表替换。
    private static Dictionary<string, ServiceDefinition> _definitions = new();

    // 查找指定种类当前生效的定义，未登记时返回 null。
    internal static ServiceDefinition? GetDefinition(string kind) => Volatile.Read(ref _definitions).GetValueOrDefault(kind);
    // 查找指定种类当前生效的服务描述，未登记时返回 null。
    internal static ServiceDescriptor? GetDescriptor(string kind) => GetDefinition(kind)?.Descriptor;

    // 为传入的全部服务描述配上加载计划，一次性替换当前定义表。
    // 说明：复制描述和依赖数组，避免外部修改影响已发布的定义。
    internal static void RegisterDescriptors(IDictionary<string, ServiceDescriptor> descriptors,
        Func<string, AssemblyPlan> assemblies)
    {
        var definitions = descriptors.ToDictionary(pair => pair.Key, pair => new ServiceDefinition(
            pair.Value with { Depends = [.. pair.Value.Depends] }, assemblies(pair.Value.AssemblyName)));
        lock (Gate) Volatile.Write(ref _definitions, definitions);
    }

    // 检查当前服务定义是否仍是准备更新时的那一份。
    // 注意：即使新定义内容相同，也不能继续提交基于旧定义的更新。
    internal static void CheckBaseline(string kind, ServiceDefinition baseline)
    {
        if (!ReferenceEquals(GetDefinition(kind), baseline))
            throw new InvalidOperationException($"Service definition changed during reload: {kind}");
    }

    // 检查单例服务是否使用规定的 main 标识。
    internal static void CheckIdentity(IServiceIdentity identity, ServiceDescriptor descriptor)
    {
        if (descriptor.IsSingleton() && identity.Uid != ServiceIdentity.Main)
            throw new InvalidOperationException($"Singleton service requires identity '{ServiceIdentity.Main}': {identity}");
    }

    // 登记新建的实例引用，拒绝重复身份和已经失效的定义。
    internal static void Register(ServiceReference reference, ServiceDefinition definition)
    {
        var id = reference.Identity;
        lock (Gate)
        {
            // 构造服务时不持锁，期间可能已发布新版本，旧实例不能再登记。
            if (!ReferenceEquals(_definitions.GetValueOrDefault(id.Kind), definition))
                throw new InvalidOperationException($"Service definition changed during creation: {id}");
            CheckIdentity(id, definition.Descriptor);
            if (!References.TryAdd((id.Kind, id.Uid), reference)) throw new Exception($"Service already exists: {id}");
        }
    }

    // 切换当前实例的运行环境，并发布新建或重启服务时使用的定义。
    // 注意：同一种服务必须只有当前这一个已登记实例。已发出的引用仍指向原邮箱。
    internal static void Commit(ServiceReference reference, ReloadRequest request,
        ref ServiceRuntime active, ServiceRuntime candidate)
    {
        var id = reference.Identity;
        lock (Gate)
        {
            CheckBaseline(id.Kind, request.Baseline);
            if (!ReferenceEquals(References.GetValueOrDefault((id.Kind, id.Uid)), reference) ||
                References.Keys.Any(k => k.Kind == id.Kind && k.Uid != id.Uid))
                throw new InvalidOperationException($"Expected one registered instance: {id}");

            var definitions = new Dictionary<string, ServiceDefinition>(_definitions) { [id.Kind] = request.Definition };
            candidate.Replace(active);
            active = candidate;
            Volatile.Write(ref _definitions, definitions);
        }
    }

    // 移除指定的实例引用，不影响后来使用同一身份登记的其他引用。
    internal static void Remove(ServiceReference reference)
    {
        var key = (reference.Identity.Kind, reference.Identity.Uid);
        lock (Gate)
        {
            if (ReferenceEquals(References.GetValueOrDefault(key), reference)) References.Remove(key);
        }
    }

    // 判断指定身份是否已有实例登记。
    internal static bool Exists(IServiceIdentity identity) => TryGetReference(identity) is not null;

    // 按服务身份查找实例引用，不存在时返回 null。
    internal static ServiceReference? TryGetReference(IServiceIdentity identity)
    {
        lock (Gate) return References.GetValueOrDefault((identity.Kind, identity.Uid));
    }

    // 取得已登记的实例引用，未找到时抛出异常。
    internal static ServiceReference Get(IServiceIdentity identity) =>
        TryGetReference(identity) ?? throw new Exception($"Service not found: {identity}");
}
