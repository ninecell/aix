using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 为测试节点提供一份省略依赖的启动清单。
public sealed class Orchestrator : IOrchestrator
{
    // 只列出 Agent，让节点自行补齐 Counter，且不启动无关的 Hub。
    public Orchestration Orchestrate() =>
        new Orchestration()
            .Services(s => s.Add<Agent>());
}
