using Aix.Hosting.Orchestration;

namespace SampleBoot;

// 提供启动测试用的编排入口，选错节点类型或方法重载时立即报错。
public static class Orchestrator
{
    // 只列出 Agent，让节点自行补齐 Counter，且不启动无关的 Hub。
    [Orchestrator("boot")]
    public static void Boot(Orchestration o) => o.Services(s => s.Add<Agent>());

    // 标记另一个节点类型的编排方法，误选时抛出异常。
    [Orchestrator("other")]
    public static void Other(Orchestration o) => throw new InvalidOperationException("Unexpected node type");

    // 与正确入口同名但没有编排特性，用于检查是否误按名称选择了重载。
    public static void Boot<T>(Orchestration o) => throw new InvalidOperationException("Unexpected overload");
}
