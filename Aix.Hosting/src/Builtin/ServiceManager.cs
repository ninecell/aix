using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;
using Aix.Logging;
using Aix.Service.Messaging;
using Aix.Service.Runtime;

namespace Aix.Hosting.Builtin;

// 按启动清单管理业务服务，停服时按相反顺序关闭实例。

[ServiceDescriptor("Aix.ServiceManager")]
// ReSharper disable once ClassNeverInstantiated.Global
internal class ServiceManager : Service.Service
{
    private static readonly Microsoft.Extensions.Logging.ILogger Log = LoggerFactory.Create<ServiceManager>();

    // 按启动顺序记录已成功初始化的服务实例。
    private readonly List<ServiceReference> _started = [];

    // 等待单个服务响应初始化或停止请求的最长时间。
    private readonly TimeSpan _timeout = TimeSpan.FromMinutes(1);

    // 已补齐依赖并排好启动顺序的服务清单。
    private List<ServiceEntry> _services = [];

    // 按清单初始化业务服务，所有实例初始化成功后返回成功响应。
    // 说明：初始化失败时按相反顺序清理已启动的实例。即使某个实例拒绝停止，也会继续清理其余实例。
    public override async Task<InitResponse> Init(InitRequest req)
    {
        if (req.Args is [List<ServiceEntry> args])
        {
            _services = args;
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

        try
        {
            await StartServices();
            return new InitResponse(true);
        }
        catch (Exception failure)
        {
            // 初始化失败后管理器也会退出，不能等后续停止请求再清理。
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

    // 按清单顺序逐个创建并初始化服务实例。
    // 说明：单例使用 main，多实例从 1 开始编号。每次只等待 Init 完成，不等待 Start 完成。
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
                await Booter.InitService(svc, new InitRequest(), _timeout);
                _started.Add(svc);
            }

            Log.Info("service up: {kind}", entry.Kind);
        }

        Log.Info("All services started, count: {Count}", _services.Count);
    }

    // 按启动顺序的逆序停止服务，所有实例退出后返回成功响应。
    // 注意：某个实例停止失败时立即中断，重试时跳过已退出的实例。
    public override async Task<StopResponse> Stop(StopRequest request)
    {
        var count = _started.Count;
        Log.Info("stopping services, count: {count}", count);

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

    // 按停止顺序列出服务实例及其累计权重和依赖。
    // 说明：重试时表中仍包含已退出的实例，实际发送停止请求时会跳过它们。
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
