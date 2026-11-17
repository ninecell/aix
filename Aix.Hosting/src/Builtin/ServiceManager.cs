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
    private readonly TimeSpan _timeout = TimeSpan.FromMinutes(1);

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
                // service manager 托管的服务，没法传启动参数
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

        // 停止顺序表:启动表的同款样式,列的是本节点起过的实例
        Context.Info(
            """
            service to stop in order:

            {services}

            """, StopTable(_started, _services)
        );

        for (var i = count - 1; i >= 0; i--)
        {
            var svc = _started[i];
            // 如果服务已经停掉，则跳过
            // 用来兼容首次停服失败后，重复发送停服请求
            if (!Reference.Exists(svc.Kind, svc.Identity)) continue;

            Context.Info("stopping service: {ref}", svc);
            await svc.Stop(request.Reason ?? "no-reason", _timeout);
        }

        Context.Info("all services stopped, count: {Count}", count);
        return new StopResponse(true);
    }

    // 停止顺序表:_started 是启动序追加的,倒着排就是停止序(与上面循环的遍历一致)。
    // Weight/Depends 不在 Reference 上,按 kind 从编排清单带出来(_started 的实例
    // 全是从 _services 起出来的,kind 必在表上;Amount>1 时同 kind 实例共用一条)。
    // 重试轮里已退场的实例也照列:表是"这一轮按什么顺序走"的图纸,跳过发生在逐个停的地方
    private static string StopTable(List<Reference> started, List<ServiceEntry> services)
    {
        var entries = services.ToDictionary(s => s.Kind);
        var heads = new[] { "#", "Kind", "Identity", "Weight", "Depends" };
        var rows = new List<string[]>();
        for (var i = started.Count - 1; i >= 0; i--)
        {
            var svc = started[i];
            var entry = entries[svc.Kind];
            rows.Add(
            [
                (started.Count - i).ToString(),
                svc.Kind,
                svc.Identity.ToString(),
                entry.Weight.ToString() ?? "",
                string.Join(", ", entry.Depends ?? [])
            ]);
        }

        return StartupOrder.Table(heads, rows);
    }

    protected override Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 本服务不热更
        return Task.FromResult(new ReloadResponse(true));
    }
}
