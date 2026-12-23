using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Aix.Service.Messaging;
using Aix.Service.Runtime;

namespace Aix.Hosting.Builtin;

// service manager

[ServiceDescriptor("Aix.ServiceManager")]
// ReSharper disable once ClassNeverInstantiated.Global
internal class ServiceManager : Service.Service
{
    private static readonly Microsoft.Extensions.Logging.ILogger Log = LoggerFactory.Create<ServiceManager>();
    private readonly List<ServiceReference> _started = [];
    private readonly TimeSpan _timeout = TimeSpan.FromMinutes(1);

    // 从 booter 传过来的，排好序的服务列表
    private List<ServiceEntry> _services = [];

    // ServiceManager 初始化: 根据节点编排策略，生成需要启动的服务列表，并计算权重
    public override async Task<InitResponse> Init(InitRequest req)
    {
        if (req.Args is [List<ServiceEntry> args])
        {
            _services = args;
            // 最终编排结果打出来:顺序/累计权重/实例数/有效依赖一目了然
            Log.Info(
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

        // Start 是无回信的自投递消息；必须在 Init 中等到子服务初始化完成，将失败传回 Booter。
        try
        {
            await StartServices();
            return new InitResponse(true);
        }
        catch (Exception failure)
        {
            // 本管理器 Init 失败后也会退出，不能再依靠它接收 Stop 或等待人工重试。
            var errors = new List<Exception> { failure };
            for (var i = _started.Count - 1; i >= 0; i--)
            {
                var svc = _started[i];
                try
                {
                    await Booter.StopAndRetire(svc, "startup failed", _timeout);
                }
                catch (Exception cleanup)
                {
                    Log.Error(cleanup, "startup cleanup failed for {service}", svc.Identity);
                    errors.Add(cleanup);
                }
            }

            if (errors.Count > 1) throw new AggregateException("Service startup and cleanup failed", errors);
            throw;
        }
    }

    private async Task StartServices()
    {
        Log.Info("Starting service, count: {Count}", _services.Count);
        foreach (var entry in _services)
        {
            var amount = entry.Amount ?? 0;
            if (amount < 1)
                throw new Exception($"amount must >= 1, actual:{amount}, service {entry.Kind}");

            Log.Info("starting service: {kind}", entry.Kind);
            for (var i = 0; i < amount; i++)
            {
                var svc = (ServiceReference)New(entry.Kind, amount == 1 ? null : (i + 1).ToString());
                // service manager 托管的服务，没法传启动参数
                await Booter.Initialize(svc, new InitRequest(), _timeout);
                _started.Add(svc);
            }

            Log.Info("service up: {kind}", entry.Kind);
        }

        Log.Info("All services started, count: {Count}", _services.Count);
    }

    // 按启动顺序的倒序，停止服务
    public override async Task<StopResponse> Stop(StopRequest request)
    {
        var count = _started.Count;
        Log.Info("stopping services, count: {count}", count);

        // 停止顺序表:启动表的同款样式,列的是本节点起过的实例
        Log.Info(
            """
            service to stop in order:

            {services}

            """, StopTable(_started, _services)
        );

        for (var i = count - 1; i >= 0; i--)
        {
            var svc = _started[i];
            Log.Info("stopping service: {ref}", svc);
            await Booter.StopAndRetire(svc, request.Reason, _timeout);
        }

        Log.Info("all services stopped, count: {Count}", count);
        return new StopResponse(true);
    }

    // 停止顺序表:_started 是启动序追加的,倒着排就是停止序(与上面循环的遍历一致)。
    // Weight/Depends 不在 Reference 上,按 kind 从编排清单带出来(_started 的实例
    // 全是从 _services 起出来的,kind 必在表上;Amount>1 时同 kind 实例共用一条)。
    // 重试轮里已退场的实例也照列:表是"这一轮按什么顺序走"的图纸,跳过发生在逐个停的地方
    private static string StopTable(List<ServiceReference> started, List<ServiceEntry> services)
    {
        var entries = services.ToDictionary(s => s.Kind);
        var heads = new[] { "#", "Kind", "Identity", "Weight", "Depends" };
        var rows = new List<string[]>();
        for (var i = started.Count - 1; i >= 0; i--)
        {
            var svc = started[i];
            var entry = entries[svc.Identity.Kind];
            rows.Add(
            [
                (started.Count - i).ToString(),
                svc.Identity.Kind,
                svc.Identity.Uid,
                entry.Weight.ToString() ?? "",
                string.Join(", ", entry.Depends ?? [])
            ]);
        }

        return StartupOrder.Table(heads, rows);
    }
}
