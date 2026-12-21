using System.Diagnostics;
using Aix.Service.Messaging;

// ReSharper disable UnusedMember.Global

namespace Aix.Service;

// ServiceBase 是所有 service 的基类
// 为了保证业务层写的各个 service 类在热更时能正常保留运行时数据
// 有2种做法:
// 1. 将所有业务数据放在 StateStore 中,框架会自动处理 state store 中的数据
// 2. 用 [Stateful] 标记需要保留的字段或属性, 由框架来处理(顺序号不能变)

public abstract partial class Service : IService
{
    #region hot-reload methods

    // 将老服务对象的状态数据，迁移到新的服务对象
    // 业务系统可以重写该方法来做自定义的迁移
    // param: serviceClass: 服务类的新版本，在热更时指的就是新加载的程序集中的类
    protected internal virtual IService MigrateTo(Type serviceClass)
    {
        Context.Info("service migration: starting");
        var sw = Stopwatch.StartNew();
        var plan = Transfer.GetPlan(GetType(), serviceClass);
        var newOne = (IService)plan.Copy(this);
        // 四张单进日志:dropped/incompatible 是"这版换过去丢了什么"的明账
        Context.Info("service migration: complete, cost:{used}", sw.Elapsed.TotalMilliseconds);
        return newOne;
    }

    #endregion


    public void Setup(IServiceContext ctx)
    {
        Kind = ctx.Kind;
        Identity = ctx.Identity;
        Context = ctx;
    }

    // 服务自身初始化方法
    // 推荐在本方法中只做自身初始化相关的工作
    // 不调用其他服务的方法，避免其他服务还没有 ready
    // Init 方法被 aix 框架 严格 按依赖顺序逐个调用
    public virtual Task<InitResponse> Init(InitRequest req)
    {
        return Task.FromResult(new InitResponse(true));
    }


    // 服务二阶段启动方法
    // 在实际业务中，一个服务的启动过程可能比较复杂
    // 比如需要跨从多个服务获取数据，然后才能完成启动
    // Start 方法会被 aix 框架在 所有服务的 Init 完成之后 "并行" 调用
    // 在 start 方法中，可以调用其他服务
    public virtual Task<Response?> Start(StartRequest request)
    {
        return Task.FromResult<Response?>(null);
    }

    // 服务自身停止方法
    // 推荐在本方法中实现服务停止前的准备工作，例如数据存盘，资源释放等
    // 本服务会被 aix 框架 严格 按照启动时的依赖顺序(倒序) 调用
    public virtual Task<StopResponse> Stop(StopRequest request)
    {
        return Task.FromResult(new StopResponse(true));
    }

    // 退出并结束本服务
    // 会被 aix 框架 并发 调用
    public virtual Task<Response?> Exit(ExitRequest request)
    {
        return Task.FromResult<Response?>(null);
    }

    public virtual Task<AdminResponse> Reload(AdminRequest request)
    {
        return Task.FromResult(new AdminResponse(true));
    }
}
