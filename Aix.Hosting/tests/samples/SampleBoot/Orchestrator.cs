using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 样例编排器:服务桶只报入口 sample.Agent
// (Agent 依赖的 sample.Counter 不在清单里,由依赖补全拉起)
// 类型直装(s.Add<Agent>):类改名/删类这里编译期就红
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate() =>
        new Orchestration()
            .Services(s => s.Add<Agent>());
}
