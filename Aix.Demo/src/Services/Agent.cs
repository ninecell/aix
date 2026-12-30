using Aix.Service.Messaging;
using Aix.Core;
using Aix.Logging;
using Aix.Demo.Configs;

namespace Aix.Demo.Services;

// 演示如何处理回声请求，并在热更新时保留服务状态。
[ServiceDescriptor("demo.Agent", Depends = ["demo.Counter"], Conf = typeof(AgentSection))]
public sealed class Agent : Service.Service
{
    private Microsoft.Extensions.Logging.ILogger Log => LoggerFactory.Create($"{Identity}");

    // 累计处理的回声请求数。
    // 注意：默认迁移按字段名匹配，私有字段也会迁移。即使 Id 不变，重命名此字段也会导致迁移失败。
    // 说明：Id 是固定编号，不要更改或复用。
    [Stateful(Id = 1)] private int _handled;
    // 最近一次回声请求的文本。
    [Stateful(Id = 2)] private string? _lastEcho;


    // 读取 [agent] 配置并记录定时间隔和标签。
    public override Task<InitResponse> Init(InitRequest req)
    {
        GetConfig(out AgentSection? conf);
        if (conf is null) throw new Exception("demo.Agent: [agent] config missing");
        Log.Info("agent conf: interval={Interval}s, label={Label}", conf.Interval, conf.Label);
        Log.Debug("debug line visible: [logging.level] demo=debug matches the kind.identity category");
        return Task.FromResult(new InitResponse(true));
    }

    // 记录本次回声请求的文本并更新计数，返回原文和最新计数。
    public Task<EchoResponse> Echo(EchoRequest request)
    {
        Log.Info("Agent.Echo called, text: {Text}", request.Text);
        _handled++;
        _lastEcho = request.Text;
        Log.Info("echo #{Count}: {Text}", _handled, request.Text);
        return Task.FromResult(new EchoResponse { Text = _lastEcho, Count = _handled });
    }
}
