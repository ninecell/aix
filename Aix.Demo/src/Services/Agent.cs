using Aix.Core.Service;
using Aix.Logging;

namespace Aix.Demo.Services;

// agent 服务: 演示 [StateField] 字段状态——热更落地后 _handled 的值要跟着搬到新实例
[Service(Kind = "demo.Agent", Depends = ["demo.Counter"])]
public sealed class Agent : ServiceBase
{
    // 处理过的消息数。Id 是序列化对位号, 定了不能改, 字段删了号也不能复用。
    // private 没问题——迁移面只看 [StateField] 标注、不限可见性;
    // 迁移的规则(Transfer)已落地, 换版流程接通后 _handled 的值就是现成的观察点
    [StateField(Id = 1)] private int _handled;


    // 回声: 计数 +1, 把内容也记进 store, 然后原样返回。
    // 消息分发还没实现, 入口形态未定稿, 先用普通方法承载逻辑
    public Task<EchoResponse> Echo(EchoRequest request)
    {
        Logger.Info("Agent.Echo called, text: {Text}", request.Text);
        _handled++;
        Store.Of("agent").Add("lastEcho", request.Text);
        Logger.Info("echo #{Count}: {Text}", _handled, request.Text);
        return Task.FromResult(new EchoResponse { Text = request.Text, Count = _handled });
    }
}
