using Aix.Core;
using Aix.Service.Messaging;
using Proto;
using ActorContext = Proto.IContext;

namespace Aix.Service.Runtime;

// Actor 持有地址和邮箱。业务类型从本次创建的运行环境中解析，不能由 producer 捕获。
internal sealed partial class ServiceActor : IActor
{
    private static long _nextInstance;
    private readonly ServiceContext _serviceContext;
    private readonly long _instanceId = Interlocked.Increment(ref _nextInstance);
    private long _generation = 1;
    private ServiceRuntime _runtime;
    private IServiceIdentity Identity => _serviceContext.Identity;
    private ServiceReference Self => (ServiceReference)_serviceContext.Self;
    internal IMessageCodec? Codec => _runtime.Service as IMessageCodec;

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

    // 切换或停止已经生效。清理失败单独报告，不能把旧代异常带进新代或误报提交失败。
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
