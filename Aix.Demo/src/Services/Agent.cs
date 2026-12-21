using Aix.Annos;
using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Demo.Configs;

namespace Aix.Demo.Services;

// agent 服务: 演示 [Stateful] 字段状态——热更落地后 _handled 的值要跟着搬到新实例
[ServiceDescriptor("demo.Agent", Depends = ["demo.Counter"], Conf = typeof(AgentSection))]
public sealed class Agent : ServiceBase
{
    // 处理过的消息数。Id 是序列化对位号, 定了不能改, 字段删了号也不能复用。
    // private 没问题——迁移面只看 [Stateful] 标注、不限可见性;
    // 迁移的规则(Transfer)已落地, 换版流程接通后 _handled 的值就是现成的观察点
    [Stateful(Id = 1)] private int _handled;


    // 配置从 [Service(Conf)] 槽进来: conf/agent.toml 由编排器的配置桶附给 Booter 装载,
    // Booter 起服务前校验过 [agent] 段, 这里用 GetConfig 取用
    // (跨程序集覆写 protected internal 钩子, 访问级别写 protected)
    protected override Task<InitResponse> Init(InitRequest req)
    {
        GetConfig(out AgentSection? conf);
        // 段不在 Boot 那关就该拦下, 走到这里还在说明链条断了, 报清楚比 NRE 强
        if (conf is null) throw new Exception("demo.Agent: [agent] config missing");
        Context.Info("agent conf: interval={Interval}s, label={Label}", conf.Interval, conf.Label);
        Context.Debug("debug line visible: [logging.level] demo=debug matches the kind.identity category");
        return Task.FromResult(new InitResponse(true));
    }

    // 回声: 计数 +1, 把内容也记进 store, 然后原样返回。
    // 消息分发还没实现, 入口形态未定稿, 先用普通方法承载逻辑
    public Task<EchoResponse> Echo(EchoRequest request)
    {
        Context.Info("Agent.Echo called, text: {Text}", request.Text);
        _handled++;
        Store.Of("agent").Add("lastEcho", request.Text);
        Context.Info("echo #{Count}: {Text}", _handled, request.Text);
        return Task.FromResult(new EchoResponse { Text = request.Text, Count = _handled });
    }
}
