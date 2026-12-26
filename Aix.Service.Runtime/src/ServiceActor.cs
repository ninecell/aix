using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using ActorContext = Proto.IContext;

namespace Aix.Service.Runtime;

// 代表一个服务实例，按邮箱顺序处理请求并管理服务对象的生命周期。
// 说明：热更新替换的是业务对象和运行环境，Actor 的地址、邮箱和服务上下文保持不变。
internal sealed partial class ServiceActor : IActor
{
    // 为新建的服务实例分配编号，区分同一身份先后创建的实例。
    private static long _nextInstance;
    // 当前实例在不同版本间共用的服务上下文。
    private readonly ServiceContext _serviceContext;
    // 本次创建的实例编号，热更新时保持不变。
    private readonly long _instanceId = Interlocked.Increment(ref _nextInstance);
    // 最后分配的版本序号，准备新版时递增，失败或取消也不复用。
    private long _generation = 1;
    // 当前处理业务请求的运行环境。
    private ServiceRuntime _runtime;
    // 此 Actor 对应的服务身份。
    private IServiceIdentity Identity => _serviceContext.Identity;
    // 指向当前 Actor 的服务引用。
    private ServiceReference Self => (ServiceReference)_serviceContext.Self;
    // 当前服务对象提供的消息编解码器，未实现时为 null。
    internal IMessageCodec? Codec => _runtime.Service as IMessageCodec;

    // 根据已登记的定义创建服务运行环境并登记实例引用。
    // 说明：此时尚未调用服务的 Init 方法。
    internal ServiceActor(IServiceIdentity identity, ActorContext ctx)
    {
        var definition = ServiceRegistry.GetDefinition(identity.Kind)
                         ?? throw new Exception($"Service not found: {identity}");
        _serviceContext = new ServiceContext(identity, ctx);
        _runtime = ServiceRuntime.Create(definition, _serviceContext, _instanceId, _generation);
        try
        {
            ServiceRegistry.Register(Self, definition);
        }
        catch
        {
            Retire(_runtime);
            throw;
        }
    }

    // 释放不再使用的服务运行环境，失败时记录并返回加载上下文编号。
    // 注意：版本切换或停止已生效，清理失败不能被误报为提交失败。
    private long? Retire(ServiceRuntime runtime)
    {
        try
        {
            runtime.Dispose();
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _serviceContext.Error("Service context unload failed: {Id}", runtime.ContextId);
            return runtime.ContextId;
        }
    }

    // 处理收到的消息，并在 Actor 停止或重启时释放运行环境、移除服务引用。
    public async Task ReceiveAsync(ActorContext actorContext)
    {
        if (actorContext.Message is Stopped or Restarting)
        {
            var failed = Retire(_runtime);
            ServiceRegistry.Remove(Self);
            Self.Retire(failed);
            return;
        }

        ServiceContext.Set(_serviceContext);
        try
        {
            await Dispatch(actorContext);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _serviceContext.Fail(e);
        }
        finally
        {
            ServiceContext.Set(null);
        }
    }
}
