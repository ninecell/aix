using Aix.Core.Service;
using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 样例编排器:组件桶报 sample.Hub,服务桶只报入口 sample.Agent
// (Agent 依赖的 sample.Counter 不在清单里,由闭包拉起)
// 类型直装(s.Add<Agent>/Kind.Of<Hub>):类改名/删类这里编译期就红
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate() =>
        new Orchestration()
            .Components(c => c.Add(Kind.Of<Hub>()))
            .Services(s => s.Add<Agent>());
}
