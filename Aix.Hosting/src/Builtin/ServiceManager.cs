using Aix.Core;
using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Builtin;

// service manager

[Service("Aix.ServiceManager", Reloadable = false)]
// ReSharper disable once ClassNeverInstantiated.Global
internal class ServiceManager : ServiceBase
{
    private readonly List<Reference> _started = [];

    // 从 booter 传过来的，排好序的服务列表
    private List<ServiceEntry> _services = [];

    // ServiceManager 初始化: 根据节点编排策略，生成需要启动的服务列表，并计算权重
    protected override Task<InitResponse> Init(InitRequest req)
    {
        var n = req.Args.Length;
        if (n == 0) return Task.FromResult(new InitResponse(true));

        if (req.Args is [List<ServiceEntry> args])
        {
            _services = args;
            // 最终编排结果打出来:顺序/累计权重/实例数/有效依赖一目了然
            Context.Info(
                """
                service to start in order:

                {services}

                """, StartupOrder.Table(_services)
            );
        }
        else
        {
            var got = string.Join(", ", req.Args.Select(a => a?.GetType().FullName ?? "null"));
            throw new Exception($"ServiceManager.Init expects List<ServiceEntry>, got: [{got}]");
        }

        return Task.FromResult(new InitResponse(true));
    }

    protected override async Task<Response?> Start(StartRequest request)
    {
        Context.Info($"Starting service, count: {_services.Count}");
        foreach (var entry in _services)
        {
            var amount = entry.Amount ?? 0;
            if (amount < 1)
                throw new Exception($"amount must >= 1, actual:{amount}, service {entry.Kind}");

            Context.Info("starting service: {kind}", entry.Kind);
            for (var i = amount - 1; i >= 0; i--)
            {
                var svc = Services.New(entry.Kind);
                await svc.Init();
                _started.Add(svc);
            }

            Context.Info("service up: {kind}", entry.Kind);
        }

        Context.Info("All services started, count: {Count}", _services.Count);
        return null;
    }

    // 按启动顺序的倒序，停止服务
    protected override async Task<StopResponse> Stop(StopRequest request)
    {
        var count = _started.Count;
        Context.Info("stopping services, count: {count}", count);
        for (var i = count - 1; i >= 0; i--)
        {
            var svc = _started[i];
            Context.Info("stopping service: {kind}.{identity}", svc.Kind, svc.Identity);
            await svc.Stop(request.Reason ?? "no-reason");
        }

        Context.Info("All services stopped, count: {Count}", count);
        return new StopResponse(true);
    }

    protected override Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 本服务不热更
        return Task.FromResult(new ReloadResponse(true));
    }
}
