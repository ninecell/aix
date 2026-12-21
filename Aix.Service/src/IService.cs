using Aix.Service.Messaging;

namespace Aix.Service;

public interface IService
{
    public string Kind { get; }

    public ServiceIdentity Identity { get; }

    public IServiceContext Context { get; }

    protected void Setup(IServiceContext ctx);

    // 服务自身初始化方法
    // 推荐在本方法中只做自身初始化相关的工作
    // 不调用其他服务的方法，避免其他服务还没有 ready
    // Init 方法被 aix 框架 严格 按依赖顺序逐个调用
    protected Task<InitResponse> Init(InitRequest req);

    // 服务二阶段启动方法
    // 在实际业务中，一个服务的启动过程可能比较复杂
    // 比如需要跨从多个服务获取数据，然后才能完成启动
    // Start 方法会被 aix 框架在 所有服务的 Init 完成之后 "并行" 调用
    // 在 start 方法中，可以调用其他服务
    protected Task<Response?> Start(StartRequest request);

    // 服务自身停止方法
    // 推荐在本方法中实现服务停止前的准备工作，例如数据存盘，资源释放等
    // 本服务会被 aix 框架 严格 按照启动时的依赖顺序(倒序) 调用
    protected Task<StopResponse> Stop(StopRequest request);

    // 退出并结束本服务
    // 会被 aix 框架 并发 调用
    protected Task<Response?> Exit(ExitRequest request);

    protected Task<AdminResponse> Reload(AdminRequest request);
}
