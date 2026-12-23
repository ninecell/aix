using Aix.Service.Messaging;
using Aix.Core;
using Aix.Logging;
using Aix.Demo.Configs;

namespace Aix.Demo.Services;

// badstop 服务: 停服异常的观察件。前 failTimes 次(配置 [badstop].failTimes)收到停止请求都抛错,
// 演示停服失败后的节点保活与人工重试(Booter.Shutdown 的 catch + StopGate.Rearm 那条腿)。
// 用大种子权重让它最先起、最后停: 一轮失败后, 排在它后面的服务都已停掉退场,
// 重试轮里 Reference.Exists 跳过已退场服务的分支(断点续停)也能被观察到。
// 失败计数是本进程这一辈子的状态: 换版会换成新实例, 计数靠 [Stateful] 迁进新实例(不标就半途失忆)
[ServiceDescriptor("demo.BadStop", Conf = typeof(BadStopSection))]
public sealed class BadStop : Service.Service
{
    private Microsoft.Extensions.Logging.ILogger Log => LoggerFactory.Create($"{Identity}");

    // 换版后不重跑 Init, 从配置读进来的阈值也要跟着迁, 不然换版后归零
    [Stateful(Id = 1)] private int _failTimes;

    // 已失败的次数; 业务 Stop 抛错不会置 _stopping, 重试轮会真重跑这段(不是空转)
    [Stateful(Id = 2)] private int _attempts;


    public override Task<InitResponse> Init(InitRequest req)
    {
        GetConfig(out BadStopSection? conf);
        // 段不在 Boot 那关就该拦下, 走到这里还在说明链条断了, 报清楚比 NRE 强
        if (conf is null) throw new Exception("demo.BadStop: [badstop] config missing");
        _failTimes = conf.FailTimes;
        Log.Info("badstop conf: failTimes={FailTimes}", conf.FailTimes);
        return Task.FromResult(new InitResponse(true));
    }

    // 前 _failTimes 次抛错, 之后放行; failTimes=0 时行为与普通服务一致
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
