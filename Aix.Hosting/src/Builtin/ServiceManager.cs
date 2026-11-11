using Aix.Core;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Hosting.Booting;
using Aix.Hosting.Loading;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Builtin;

// service manager

[Service(Kind = "Aix.ServiceManager")]
// ReSharper disable once ClassNeverInstantiated.Global
internal class ServiceManager : ServiceBase
{
    private List<ServiceEntry> OrderedServices { get; set; }

    // ServiceManager 初始化: 根据节点编排策略，生成需要启动的服务列表，并计算权重
    protected override Task<InitResponse> Init(InitRequest req)
    {
        var metas = Meta.Metas;
        // 编排器在业务程序集里,有且只有一个;清单是纯数据(kind 字符串/条目级依赖与权重),
        // 框架拿到手后不碰业务类型,不钉业务程序集
        var assemblies = AppLoader.Assemblies();
        var orchestrator = OrchestratorFinder.Find(assemblies.SelectMany(OrchestratorFinder.Types));
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception("Orchestrate() returned null");

        List<ServiceEntry> entries = [.. orchestration.ServiceEntries.Entries];
        OrderedServices = StartupOrder.Expand(entries, metas);

        // 最终编排结果打出来:顺序/累计权重/实例数/有效依赖一目了然
        // (登记表此刻就是 Discover 的结果,Meta.Metas 取的就是它)
        Context.Info(StartupOrder.Table(OrderedServices, Meta.Metas));

        return Task.FromResult(new InitResponse(true));
    }

    protected override Task<Response?> Start(StartRequest request)
    {
        Context.Info($"Starting service, count: {OrderedServices.Count}");
        foreach (var entry in OrderedServices)
        {
            // TODO Init 握手:现在只 spawn+登记,服务的 Init 还没人调(Runtime 分发落地后补)
            Services.New(entry.Kind);
            Context.Info("service up: {kind}", entry.Kind);
        }

        Context.Info("All services started, count: {Count}", OrderedServices.Count);
        return Task.FromResult<Response?>(null);
    }
}
