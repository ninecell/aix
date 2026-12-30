using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 提供启动测试用的编排入口，选错节点类型或方法重载时立即报错。
public static class Orchestrator
{
    // 只列出 Agent，让节点自行补齐 Counter，且不启动无关的 Hub。
    [Orchestrator("boot")]
    public static void Boot(Orchestration o) => o.Services(s => s.Add<Agent>());

    // 检查启动 boot 节点时是否误选了 other 节点的编排入口。
    [Orchestrator("other")]
    public static void Other(Orchestration o) => throw new InvalidOperationException("Unexpected node type");

    // 检查是否仅凭方法名就误选了未标注编排特性的重载。
    public static void Boot<T>(Orchestration o) => throw new InvalidOperationException("Unexpected overload");
}
