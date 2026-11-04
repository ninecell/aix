using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 样例编排器:组件桶报 sample.Hub,服务桶只报入口 sample.Agent
// (Agent 依赖的 sample.Counter 不在清单里,由闭包拉起)
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate() =>
        new Orchestration()
            .Components(c => c.Add("sample.Hub"))
            .Services(s => s.Add("sample.Agent"));
}
