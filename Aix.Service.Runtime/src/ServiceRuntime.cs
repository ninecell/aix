using System.Reflection;
using Aix.Alc;
using Aix.Conf;
using Aix.Core;

namespace Aix.Service.Runtime;

// 管理一个服务实例在某个版本使用的业务对象、请求处理方法和程序集加载环境。
// 说明：服务地址和邮箱属于 Actor，切换版本时不随运行环境一起释放。
internal sealed partial class ServiceRuntime : IDisposable
{
    // 负责加载当前版本服务实现的上下文。
    private readonly AssemblyContext _context;
    // 当前版本的服务对象，释放运行环境时清除。
    private Service? _service;

    // 为已创建的服务对象建立请求与处理方法的对应关系。
    private ServiceRuntime(AssemblyContext context, Service service)
    {
        _context = context;
        _service = service;
        _handlers = BuildHandlers(service.GetType());
    }

    // 取得当前版本的服务对象，运行环境已释放时抛出异常。
    internal Service Service => _service ?? throw new ObjectDisposedException(nameof(ServiceRuntime));
    // 标识当前版本所在的程序集加载上下文。
    internal long ContextId => _context.Id;

    // 按已发布的服务定义创建运行环境和初始服务对象。
    internal static ServiceRuntime Create(ServiceDefinition definition, IServiceContext context,
        long instanceId, long generation)
    {
        var id = context.Identity;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(instanceId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        var version = new ServiceVersion(instanceId, generation);
        var alc = ServiceRegistry.CreateContext(definition.Plan, $"{id.Kind}:{id.Uid}", version);
        return Load(definition.Descriptor, context, alc, null);
    }

    // 创建候选运行环境并迁移当前对象的状态，暂不切换正在使用的版本。
    // 注意：只能从当前活动的非候选版本迁移，须沿用同一服务上下文并指定更大的版本序号。
    internal ServiceRuntime Prepare(ServiceDefinition definition, IServiceContext context, long generation)
    {
        var previous = Service;
        var version = ServiceRegistry.VersionOf(_context.Info);
        if (version is not { IsCandidate: false } || generation <= version.Generation ||
            _context.Info.State != ContextState.Active || !ReferenceEquals(context, previous.Context))
            throw new InvalidOperationException($"Invalid service generation: {ContextId} -> {generation}");

        var candidate = new ServiceVersion(version.InstanceId, generation, ContextId);
        var alc = ServiceRegistry.CreateContext(definition.Plan, _context.Name, candidate);
        return Load(definition.Descriptor, context, alc, previous);
    }

    // 提交热更新时，让候选版本的加载上下文接替旧上下文。
    // 说明：新版程序集可供共享，旧上下文不再接受新的访问。
    // 注意：此方法不释放旧运行环境，提交完成后仍需单独释放。
    internal void Replace(ServiceRuntime previous)
    {
        ServiceRegistry.Replace(previous._context, _context);
    }

    // 加载并校验服务实现，创建或迁移服务对象，设置上下文并检查配置。
    // 注意：迁移结果必须是指定类型的新对象，不能复用旧对象。
    private static ServiceRuntime Load(ServiceDescriptor descriptor, IServiceContext context, AssemblyContext alc, Service? previous)
    {
        var id = context.Identity;
        try
        {
            var assembly = alc.Require(descriptor.AssemblyName);
            // 已要求找不到类型时抛出异常，成功返回的类型不会为 null。
            var type = assembly.GetType(descriptor.ClassName, throwOnError: true)!;
            var attr = type.GetCustomAttribute<ServiceDescriptorAttribute>();
            if (attr is null || attr.Kind != id.Kind || descriptor.Kind != id.Kind || !typeof(Service).IsAssignableFrom(type))
                throw new Exception($"Service entry mismatch: {descriptor.ClassName}");
            var instance = previous is null ? Activator.CreateInstance(type) : previous.MigrateTo(type);
            if (instance is not Service service || service.GetType() != type || ReferenceEquals(service, previous))
                throw new InvalidOperationException($"Invalid service instance: {type.FullName}");
            service.Setup(context);
            CheckConfig(attr);
            return new ServiceRuntime(alc, service);
        }
        catch
        {
            alc.Dispose();
            throw;
        }
    }

    // 检查服务声明的配置节是否存在并通过自身校验。
    private static void CheckConfig(ServiceDescriptorAttribute attr)
    {
        if (attr.Conf is not { } type) return;
        if (!Config.Space("main").TryGet(type, out var value) || value is not Section section)
            throw new ConfigException($"Service config not found: {attr.Kind}. {((Section)Activator.CreateInstance(type)!).Sample()}");
        if (!section.Validate(out var messages))
            throw new ConfigException($"Service config invalid: {attr.Kind}. {string.Join("; ", messages)}");
    }

    // 清除业务对象和处理方法的引用，并请求卸载本版本的加载上下文。
    // 说明：仍有其他上下文使用该版本的程序集时，卸载会推迟到最后一次访问结束。
    public void Dispose()
    {
        // 在清除业务对象前先阻止该环境参与提交，锁外再执行卸载回调。
        using (_context.LockState())
        {
            if (_service is null) return;
            if (_context.Info.State == ContextState.Active) _context.StopAccepting();
            _handlers.Clear();
            _service = null;
        }
        _context.Dispose();
    }
}
