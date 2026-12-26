using Aix.Service.Messaging;
using Aix.Core;
using Aix.Logging;
using Aix.Demo.Configs;

namespace Aix.Demo.Services;

// 模拟服务拒绝停止，演示节点如何在停服失败后等待重试。
[ServiceDescriptor("demo.BadStop", Conf = typeof(BadStopSection))]
public sealed class BadStop : Service.Service
{
    private Microsoft.Extensions.Logging.ILogger Log => LoggerFactory.Create($"{Identity}");

    // 配置指定的模拟失败次数。
    // 注意：热更新后不会重新调用 Init，必须将此值迁移到新实例。
    [Stateful(Id = 1)] private int _failTimes;

    // 已经模拟的停服失败次数，热更新后继续累计。
    [Stateful(Id = 2)] private int _attempts;


    // 从 [badstop] 配置中读取要模拟的失败次数。
    public override Task<InitResponse> Init(InitRequest req)
    {
        GetConfig(out BadStopSection? conf);
        if (conf is null) throw new Exception("demo.BadStop: [badstop] config missing");
        _failTimes = conf.FailTimes;
        Log.Info("badstop conf: failTimes={FailTimes}", conf.FailTimes);
        return Task.FromResult(new InitResponse(true));
    }

    // 在达到设定的失败次数前抛出异常，之后接受停止请求。
    public override Task<StopResponse> Stop(StopRequest request)
    {
        if (_attempts < _failTimes)
        {
            _attempts++;
            throw new Exception($"demo.BadStop: stop failed on purpose (attempt {_attempts}/{_failTimes})");
        }

        Log.Info("badstop: allowing stop after {Count} failed attempt(s)", _attempts);
        return Task.FromResult(new StopResponse(true));
    }
}
