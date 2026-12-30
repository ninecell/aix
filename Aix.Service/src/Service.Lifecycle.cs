using Aix.Core;
using Aix.Service.Messaging;

// ReSharper disable UnusedMember.Global

namespace Aix.Service;

public abstract partial class Service
{
    // 将当前服务的状态迁移到新版本，返回新的服务对象。
    // 说明：默认按新版标有 Stateful 的可写成员名读取旧值，找不到时保留新成员的初始值。
    // 注意：同类型的引用成员会共享对象。更新可能取消，迁移时不要修改原对象或共享的数据。
    // 注意：必须返回类型恰好为 serviceClass 的新对象。运行时会在迁移后设置上下文，不会重新调用 Init 或 Start。
    protected internal virtual IService MigrateTo(Type serviceClass)
    {
        var plan = Transfer.GetPlan(GetType(), serviceClass);
        return (IService)plan.Copy(this);
    }

    // 为新建或迁移后的服务对象设置身份和运行上下文。
    public void Setup(IServiceContext ctx)
    {
        Identity = ctx.Identity;
        Context = ctx;
    }

    // 初始化服务自身的状态并报告是否成功。
    // 说明：初始化成功后，当前 Actor 会给自己发送 StartRequest；拒绝或抛出异常时则发送 ExitRequest。
    // 注意：其他服务此时可能尚未初始化。
    public virtual Task<InitResponse> Init(InitRequest req)
    {
        return Task.FromResult(new InitResponse(true));
    }


    // 执行本服务初始化成功后的启动工作。
    // 注意：启动请求单独排队，收到初始化成功的响应不代表启动已完成，也不代表其他服务已就绪。
    public virtual Task<Response?> Start(StartRequest request)
    {
        return Task.FromResult<Response?>(null);
    }

    // 为停止服务做准备，例如保存数据，并报告是否可以退出。
    // 说明：成功后运行时会安排退出；返回失败或抛出异常时不会强制退出，可以再次请求停止。
    public virtual Task<StopResponse> Stop(StopRequest request)
    {
        return Task.FromResult(new StopResponse(true));
    }

    // 在停止 Actor 前完成最后的清理。
    // 注意：运行时忽略返回值。即使清理抛出异常，仍会请求停止 Actor。
    public virtual Task<Response?> Exit(ExitRequest request)
    {
        return Task.FromResult<Response?>(null);
    }
}
