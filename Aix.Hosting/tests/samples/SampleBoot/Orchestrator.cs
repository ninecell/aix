using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 同一程序集为不同节点提供独立的启动清单。
public static class Orchestrator
{
    // 只列出 Agent，让节点自行补齐 Counter，且不启动无关的 Hub。
    [Orchestrator("boot")]
    public static void Boot(Orchestration o) => o.Services(s => s.Add<Agent>());

    // 未选中的节点和同名重载都不能被执行。
    [Orchestrator("other")]
    public static void Other(Orchestration o) => throw new InvalidOperationException("Unexpected node type");

    public static void Boot<T>(Orchestration o) => throw new InvalidOperationException("Unexpected overload");
}
