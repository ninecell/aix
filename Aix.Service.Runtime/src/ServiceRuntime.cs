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

    // 表示当前加载上下文是否已被新版本替换。
    private bool _replaced;

    // 按已发布的服务定义创建运行环境和初始服务对象。
    internal static ServiceRuntime Create(ServiceDefinition definition, IServiceContext context,
        long instanceId, long generation)
    {
        var id = context.Identity;
        var alc = ContextRegistry.CreateService($"{id.Kind}:{id.Uid}", instanceId, generation, definition.Plan);
        return Load(definition.Descriptor, context, alc, null);
    }

    // 创建候选运行环境并迁移当前对象的状态，暂不切换正在使用的版本。
    internal ServiceRuntime Prepare(ServiceDefinition definition, IServiceContext context, long generation)
    {
        var previous = Service;
        var alc = ContextRegistry.CreateServiceCandidate(_context, generation, definition.Plan);
        return Load(definition.Descriptor, context, alc, previous);
    }

    // 将本版本的加载上下文设为当前版本，并标记被替换的旧版本。
    internal void Replace(ServiceRuntime previous)
    {
        _context.ReplaceService(previous._context);
        previous._replaced = true;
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

    // 清除业务对象和处理方法的引用，并释放本版本的加载上下文。
    public void Dispose()
    {
        if (_service is null) return;
        _handlers.Clear();
        _service = null;
        // 切换时已标记旧上下文待卸载。此处结束切换期间的访问，让卸载回调在提交锁外执行。
        if (_replaced) _context.Release();
        else _context.Dispose();
    }
}
