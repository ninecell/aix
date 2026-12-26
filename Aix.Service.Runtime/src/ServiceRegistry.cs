using Aix.Alc;
using Aix.Core;

namespace Aix.Service.Runtime;

// 描述和装载内容来自同一次发布，创建或重启不能分别查两张版本可能不同的表。
internal sealed record ServiceDefinition(ServiceDescriptor Descriptor, AssemblyPlan Assemblies);

internal static class ServiceRegistry
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<(string Kind, string Uid), ServiceReference> References = new();
    private static Dictionary<string, ServiceDefinition> _definitions = new();

    internal static ServiceDefinition? GetDefinition(string kind) => Volatile.Read(ref _definitions).GetValueOrDefault(kind);
    internal static ServiceDescriptor? GetDescriptor(string kind) => GetDefinition(kind)?.Descriptor;

    internal static void RegisterDescriptors(IDictionary<string, ServiceDescriptor> descriptors,
        Func<string, AssemblyPlan> assemblies)
    {
        var definitions = descriptors.ToDictionary(pair => pair.Key, pair => new ServiceDefinition(
            pair.Value with { Depends = [.. pair.Value.Depends] }, assemblies(pair.Value.AssemblyName)));
        lock (Gate) Volatile.Write(ref _definitions, definitions);
    }

    // 两份定义即使内容相同，也可能已经提交过一次换代。
    internal static void CheckBaseline(string kind, ServiceDefinition baseline)
    {
        if (!ReferenceEquals(GetDefinition(kind), baseline))
            throw new InvalidOperationException($"Service definition changed during reload: {kind}");
    }

    internal static void CheckIdentity(IServiceIdentity identity, ServiceDescriptor descriptor)
    {
        if (descriptor.IsSingleton() && identity.Uid != ServiceIdentity.Main)
            throw new InvalidOperationException($"Singleton service requires identity '{ServiceIdentity.Main}': {identity}");
    }

    internal static void Register(ServiceReference reference, ServiceDefinition definition)
    {
        var id = reference.Identity;
        lock (Gate)
        {
            // 构造业务实例时不持锁；若期间已经提交新版，旧实例不能登记。
            if (!ReferenceEquals(_definitions.GetValueOrDefault(id.Kind), definition))
                throw new InvalidOperationException($"Service definition changed during creation: {id}");
            CheckIdentity(id, definition.Descriptor);
            if (!References.TryAdd((id.Kind, id.Uid), reference)) throw new Exception($"Service already exists: {id}");
        }
    }

    // 只允许单实例交接。已发放的引用仍指向原邮箱，新建或重启则读取提交后的定义。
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

    internal static void Remove(ServiceReference reference)
    {
        var key = (reference.Identity.Kind, reference.Identity.Uid);
        lock (Gate)
        {
            if (ReferenceEquals(References.GetValueOrDefault(key), reference)) References.Remove(key);
        }
    }

    internal static bool Exists(IServiceIdentity identity) => TryGetReference(identity) is not null;

    internal static ServiceReference? TryGetReference(IServiceIdentity identity)
    {
        lock (Gate) return References.GetValueOrDefault((identity.Kind, identity.Uid));
    }

    internal static ServiceReference Get(IServiceIdentity identity) =>
        TryGetReference(identity) ?? throw new Exception($"Service not found: {identity}");
}
